using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using ArquitecturaBase.Domain.Modules.Arca;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Infrastructure.Modules.Arca.Invoicing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Invoicing;

/// <summary>
/// M12: los cachés de WSFEv1 (tablas y puntos de venta) con Redis real y un WSFEv1 que no contesta. Una espera que vence,
/// mientras otro host lee WSFEv1 o porque cortó la lectura propia, responde no disponible sin volver a leerlo ni avisar de
/// Redis, que respondió.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ArcaInvoicingCacheTests(ApiFactory factory)
{
    private const string CatalogKey = "voucher-types";
    private static readonly DateOnly BusinessDay = new(2026, 12, 13);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_table_whose_wait_runs_out_while_another_host_reads_it_is_unavailable_without_reading_it_again()
    {
        var wsfe = new SilentWsfe();
        var prefix = NewPrefix();
        var connectionId = Guid.CreateVersion7();
        await using var reading = await HostAsync(prefix, wsfe, waitSeconds: 30);
        await using var waiting = await HostAsync(prefix, wsfe, waitSeconds: 1);
        var logger = new FakeLogger<ArcaCatalogFeedCache>();
        var first = FeedCache(reading, new FakeLogger<ArcaCatalogFeedCache>()).ReadAsync(connectionId, CatalogKey, BusinessDay, Ct);
        await wsfe.Entered.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        var waited = await FeedCache(waiting, logger).ReadAsync(connectionId, CatalogKey, BusinessDay, Ct);

        Assert.Equal(1, wsfe.Calls);
        Assert.Null(waited.Items);
        Assert.Equal(ArcaConnectionErrors.Unavailable.Code, waited.FailureCode);
        Assert.Empty(logger.Collector.GetSnapshot());
        wsfe.Answer();
        Assert.NotNull((await first).Items);
    }

    [Fact]
    public async Task A_table_read_its_wait_cuts_is_unavailable_without_reading_it_again()
    {
        var wsfe = new SilentWsfe();
        await using var host = await HostAsync(NewPrefix(), wsfe, waitSeconds: 1);
        var logger = new FakeLogger<ArcaCatalogFeedCache>();

        var read = await FeedCache(host, logger).ReadAsync(Guid.CreateVersion7(), CatalogKey, BusinessDay, Ct);

        Assert.Equal(1, wsfe.Calls);
        Assert.Null(read.Items);
        Assert.Equal(ArcaConnectionErrors.Unavailable.Code, read.FailureCode);
        Assert.Empty(logger.Collector.GetSnapshot());
    }

    [Fact]
    public async Task Points_of_sale_whose_wait_runs_out_while_another_host_reads_them_are_unavailable_without_reading_them_again()
    {
        var wsfe = new SilentWsfe();
        var prefix = NewPrefix();
        var session = Session();
        await using var reading = await HostAsync(prefix, wsfe, waitSeconds: 30);
        await using var waiting = await HostAsync(prefix, wsfe, waitSeconds: 1);
        var logger = new FakeLogger<ArcaPointsOfSaleCache>();
        var first = PointsCache(reading, new FakeLogger<ArcaPointsOfSaleCache>()).ReadAsync(session, Ct);
        await wsfe.Entered.WaitAsync(TimeSpan.FromSeconds(10), Ct);

        var waited = await PointsCache(waiting, logger).ReadAsync(session, Ct);

        Assert.Equal(1, wsfe.Calls);
        Assert.Equal(ArcaServiceCheckStatus.Unavailable, waited.Status);
        Assert.Empty(logger.Collector.GetSnapshot());
        wsfe.Answer();
        Assert.Equal(ArcaServiceCheckStatus.Ready, (await first).Status);
    }

    [Fact]
    public async Task Points_of_sale_read_its_wait_cuts_are_unavailable_without_reading_them_again()
    {
        var wsfe = new SilentWsfe();
        await using var host = await HostAsync(NewPrefix(), wsfe, waitSeconds: 1);
        var logger = new FakeLogger<ArcaPointsOfSaleCache>();

        var read = await PointsCache(host, logger).ReadAsync(Session(), Ct);

        Assert.Equal(1, wsfe.Calls);
        Assert.Equal(ArcaServiceCheckStatus.Unavailable, read.Status);
        Assert.Empty(logger.Collector.GetSnapshot());
    }

    private Task<CacheTestHost> HostAsync(string prefix, SilentWsfe wsfe, int waitSeconds) =>
        CacheTestHost.CreateAsync(factory.RedisConnectionString, prefix, _ => Task.FromResult<string?>(null), Ct, waitSeconds,
            services: services =>
            {
                services.AddSingleton<IArcaCatalogFeedSource>(wsfe);
                services.AddSingleton<IArcaInvoicingClient>(wsfe);
            });

    private static ArcaCatalogFeedCache FeedCache(CacheTestHost host, FakeLogger<ArcaCatalogFeedCache> logger) =>
        new(host.Cache, host.Services.GetRequiredService<IServiceScopeFactory>(), logger);

    private static ArcaPointsOfSaleCache PointsCache(CacheTestHost host, FakeLogger<ArcaPointsOfSaleCache> logger) =>
        new(host.Cache, host.Services.GetRequiredService<IServiceScopeFactory>(), logger);

    private static ArcaServiceSession Session() => new(
        new ArcaCertificateRef(Guid.CreateVersion7(), Guid.CreateVersion7(), "20111111112", ArcaEnvironment.Testing, "protected-key", "certificate"),
        new ArcaTicketOutcome.Ready("token", "sign", new DateTime(2026, 12, 14, 0, 0, 0, DateTimeKind.Utc)));

    private static string NewPrefix() => $"arca-invoicing-cache-tests:{Guid.CreateVersion7():N}";

    /// <summary>
    /// WSFEv1 que no contesta la primera lectura hasta <see cref="Answer"/> o hasta que la corten; las siguientes contestan al
    /// momento, así una lectura repetida se ve en <see cref="Calls"/> sin colgar la prueba.
    /// </summary>
    private sealed class SilentWsfe : IArcaCatalogFeedSource, IArcaInvoicingClient
    {
        private readonly TaskCompletionSource answered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int calls;

        public Task Entered => entered.Task;
        public int Calls => Volatile.Read(ref calls);

        public void Answer() => answered.TrySetResult();

        public async Task<StructuredFeedReadResponse> ReadAsync(Guid connectionId, string catalogKey, DateOnly date,
            CancellationToken cancellationToken)
        {
            await WaitFirstAsync(cancellationToken);
            return new StructuredFeedReadResponse([]);
        }

        public async Task<ArcaServiceReply<IReadOnlyList<ArcaPointOfSale>>> ListPointsOfSaleAsync(ArcaCertificateRef certificate,
            ArcaTicketOutcome.Ready ticket, CancellationToken cancellationToken)
        {
            await WaitFirstAsync(cancellationToken);
            return ArcaServiceReply.Ready<IReadOnlyList<ArcaPointOfSale>>([new ArcaPointOfSale(1, "CAE", false, null)]);
        }

        private async Task WaitFirstAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) != 1) return;
            entered.TrySetResult();
            await answered.Task.WaitAsync(cancellationToken);
        }

        public Task<ArcaServiceReply<bool>> CheckServerAsync(ArcaEnvironment environment, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ArcaServiceReply<long>> GetLastAuthorizedAsync(ArcaCertificateRef certificate, ArcaTicketOutcome.Ready ticket,
            int pointOfSale, int voucherType, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ArcaServiceReply<ArcaAuthorization>> RequestAuthorizationAsync(ArcaCertificateRef certificate,
            ArcaTicketOutcome.Ready ticket, ArcaVoucherRequest voucher, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ArcaServiceReply<ArcaIssuedVoucher?>> FindVoucherAsync(ArcaCertificateRef certificate, ArcaTicketOutcome.Ready ticket,
            int pointOfSale, int voucherType, long number, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ArcaServiceReply<IReadOnlyList<ArcaParameter>>> ListParametersAsync(ArcaCertificateRef certificate,
            ArcaTicketOutcome.Ready ticket, ArcaParameterTable table, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
