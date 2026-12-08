using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Arca;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Registry;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Domain.Modules.Arca.Invoicing;
using ArquitecturaBase.Domain.Modules.Arca.Registry;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Wolverine;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Invoicing;

/// <summary>
/// ADR 0028, ADR 0039 (MW5, AB-298): encolar o revisar un comprobante publica <see cref="ArcaVouchersPending"/> en su unidad de trabajo;
/// Wolverine mantiene la numeración secuencial estricta por punto de venta y tipo, concilia antes de reenviar un intento incierto y genera
/// el PDF fiscal enseguida después de confirmar el CAE; al arrancar retoma comprobantes abiertos.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ArcaVouchersPendingTests(ApiFactory factory) : IDisposable
{
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Silence = TimeSpan.FromMilliseconds(800);
    private readonly FakeArcaCertificateAuthority authority = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Wolverine_issues_vouchers_in_strict_sequential_order_per_pos_and_type_reconciles_uncertain_attempts_and_attaches_pdfs_right_after_cae()
    {
        var connection = factory.NewDatabaseConnectionString("arca_vouchers_mw5");
        await ApiFactory.CreateSchemaAsync(connection, Ct);

        var arca = new FakeArca(factory.Clock);
        var files = new ArcaMemoryFiles();

        await using var host = Host(connection, arca, files, background: true);
        await host.Services.SeedDatabaseAsync(Ct);
        await ConnectAsync(host);

        // Un rollback no dispara ningún pedido a ARCA.
        await using (var scope = host.Services.CreateAsyncScope())
        {
            var rolledBack = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                scope.ServiceProvider.GetRequiredService<IMessageOutbox>().Publish(new ArcaVouchersPending());
                return Task.FromResult(Result.Failure(UserErrors.NotFound));
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(rolledBack.IsFailure);
        }

        await Task.Delay(Silence, Ct);
        Assert.Equal(0, arca.Calls("FECAESolicitar", FakeArca.InvoicingService));

        var today = ArcaIssueDateWindow.Today(factory.Clock.GetUtcNow().UtcDateTime);

        // Primer comprobante: respuesta perdida después de autorizar (incierto). Segundo y tercero: detrás en la misma secuencia.
        arca.Vouchers.Enqueue(FakeArcaVoucherFault.LoseResponseAfterAuthorizing);
        var first = ArcaVoucherScenario.Order(today);
        var second = ArcaVoucherScenario.Order(today);
        var third = ArcaVoucherScenario.Order(today);

        await EnqueueAsync(host, first);
        await EnqueueAsync(host, second);
        await EnqueueAsync(host, third);

        // El primero queda incierto con el número 1 retenido, los otros esperan en cola sin saltearlo y Wolverine programa el reintento.
        await UntilAsync(async () => (await VoucherAsync(host, first.RequestKey)).State == ArcaVoucherState.Uncertain);
        Assert.Equal((long?)1, (await VoucherAsync(host, first.RequestKey)).Number);
        Assert.Equal(ArcaVoucherState.Queued, (await VoucherAsync(host, second.RequestKey)).State);
        Assert.Null((await VoucherAsync(host, second.RequestKey)).Number);
        await UntilAsync(async () => await ScheduledCountAsync(connection) > 0);

        // Pasada la espera, Wolverine concilia el #1 con FECompConsultar (sin volver a llamar FECAESolicitar para el #1), emite #2 y #3
        // seguidos y genera los tres PDFs enseguida después de cada CAE.
        factory.Clock.Advance(TimeSpan.FromSeconds(35));
        await host.Services.GetRequiredService<IMessageBus>().PublishAsync(new ArcaVouchersPending());

        await UntilAsync(async () =>
            (await VoucherAsync(host, first.RequestKey)).PdfStorageKey is not null
            && (await VoucherAsync(host, second.RequestKey)).PdfStorageKey is not null
            && (await VoucherAsync(host, third.RequestKey)).PdfStorageKey is not null);

        var row1 = await VoucherAsync(host, first.RequestKey);
        var row2 = await VoucherAsync(host, second.RequestKey);
        var row3 = await VoucherAsync(host, third.RequestKey);

        Assert.Equal((ArcaVoucherState.Authorized, (long?)1), (row1.State, row1.Number));
        Assert.Equal((ArcaVoucherState.Authorized, (long?)2), (row2.State, row2.Number));
        Assert.Equal((ArcaVoucherState.Authorized, (long?)3), (row3.State, row3.Number));
        Assert.Equal(1, arca.Calls("FECompConsultar", FakeArca.InvoicingService));
        Assert.Equal(3, arca.Calls("FECAESolicitar", FakeArca.InvoicingService));

        // Otra secuencia (nota de crédito C, tipo 13 en el mismo punto de venta) lleva su propia numeración desde 1 y su propio PDF.
        var creditNoteKey = Guid.CreateVersion7();
        var creditNote = await host.Services.ExecuteScopeAsync(services =>
            services.GetRequiredService<IArcaVoucherService>().EnqueueCreditNoteAsync(creditNoteKey, first.RequestKey, Ct));
        Assert.True(creditNote.IsSuccess, creditNote.IsFailure ? creditNote.Error.Code : null);

        await UntilAsync(async () => (await VoucherAsync(host, creditNoteKey)).PdfStorageKey is not null);
        var noteRow = await VoucherAsync(host, creditNoteKey);
        Assert.Equal((ArcaVoucherState.Authorized, 13, (long?)1), (noteRow.State, noteRow.VoucherType, noteRow.Number));
        Assert.Equal(4, files.Objects.Count);
    }

    [Fact]
    public async Task A_queued_voucher_at_startup_is_issued_and_gets_its_pdf_when_the_api_starts()
    {
        var connection = factory.NewDatabaseConnectionString("arca_vouchers_startup");
        await ApiFactory.CreateSchemaAsync(connection, Ct);

        var arca = new FakeArca(factory.Clock);
        var files = new ArcaMemoryFiles();
        var today = ArcaIssueDateWindow.Today(factory.Clock.GetUtcNow().UtcDateTime);
        var order = ArcaVoucherScenario.Order(today);

        await using (var offline = Host(connection, arca, files, background: false))
        {
            await offline.Services.SeedDatabaseAsync(Ct);
            await ConnectAsync(offline);
            await EnqueueAsync(offline, order);
            Assert.Equal(ArcaVoucherState.Queued, (await VoucherAsync(offline, order.RequestKey)).State);
        }

        await using var online = Host(connection, arca, files, background: true);
        _ = online.Services;

        await UntilAsync(async () => (await VoucherAsync(online, order.RequestKey)).PdfStorageKey is not null);
        var issued = await VoucherAsync(online, order.RequestKey);
        Assert.Equal((ArcaVoucherState.Authorized, (long?)1), (issued.State, issued.Number));
    }

    public void Dispose() => authority.Dispose();

    private WebApplicationFactory<Program> Host(string connection, FakeArca arca, ArcaMemoryFiles files, bool background) =>
        factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("Arca:Invoicing:Worker:ProcessInBackground", background ? "true" : "false")
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<FakeArca>();
                services.AddSingleton(arca);
                services.RemoveAll<IPrivateFileStore>();
                services.AddSingleton<IPrivateFileStore>(files);
            }));

    private async Task ConnectAsync(WebApplicationFactory<Program> host)
    {
        var nowUtc = factory.Clock.GetUtcNow().UtcDateTime;
        var connection = ArcaPersistenceScenario.NewConnection();
        var certificateId = Guid.CreateVersion7();
        var credentials = host.Services.GetRequiredService<IArcaCredentialService>();
        var request = credentials.CreateRequest(connection.Id, certificateId, ArcaPersistenceScenario.Cuit, "plataforma");
        var issued = authority.Issue(request.RequestPem, ArcaEnvironment.Testing, nowUtc.AddYears(1));
        var inspected = credentials.Inspect(
            connection.Id, certificateId, request.ProtectedPrivateKey, issued, ArcaPersistenceScenario.Cuit, ArcaEnvironment.Testing, nowUtc).Value;

        await using var scope = host.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
        {
            var connections = scope.ServiceProvider.GetRequiredService<IArcaConnectionRepository>();
            connections.Add(connection);
            var certificate = ArcaCertificate.Request(certificateId, connection.Id, "plataforma", request.RequestPem, request.ProtectedPrivateKey).Value;
            certificate.Load(inspected.CertificatePem, inspected.NotBeforeUtc, inspected.NotAfterUtc, inspected.Thumbprint);
            certificate.Promote();
            connections.Add(certificate);
            connection.CertificateLoaded();
            connection.RecordTest(passed: true, familiesComplete: true, nowUtc);

            var settings = ArcaInvoicingSettings.Create(connection.Id);
            settings.ChoosePointOfSale(ArcaVoucherScenario.PointOfSale);
            settings.SetVoucherData("27-28765433-8", new DateOnly(2019, 3, 1));
            scope.ServiceProvider.GetRequiredService<IArcaInvoicingRepository>().Add(settings);
            scope.ServiceProvider.GetRequiredService<IArcaRegistryRepository>().Add(
                ArcaRegistryCompany.Create(connection.Id, "Lucía Fernández", ArcaVatCondition.Monotax, "Av. San Martín 1250, Pergamino"));
            return Task.FromResult(Result.Success());
        }, CommitPolicy.OnSuccess, Ct);
    }

    private static async Task EnqueueAsync(WebApplicationFactory<Program> host, ArcaVoucherOrder order)
    {
        await using var scope = host.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<IArcaVoucherService>().EnqueueAsync(order, Ct);
        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
    }

    private static async Task<ArcaVoucherResponse> VoucherAsync(WebApplicationFactory<Program> host, Guid requestKey)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return Assert.Single(await scope.ServiceProvider.GetRequiredService<IArcaVoucherReviewService>().ListAsync([requestKey], Ct));
    }

    private static async Task<long> ScheduledCountAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Scheduled'",
            connection);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (!await condition())
        {
            Assert.True(TimeProvider.System.GetElapsedTime(started) < Promptly, "Wolverine did not finish ARCA voucher issuance in time.");
            await Task.Delay(40, Ct);
        }
    }
}

file static class ServiceProviderScopeExtensions
{
    public static async Task<T> ExecuteScopeAsync<T>(this IServiceProvider services, Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }
}
