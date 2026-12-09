using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Arca;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Infrastructure.Modules.Arca;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Connection;

/// <summary>
/// El ticket compartido con PostgreSQL y FakeArca. Cada paso del proveedor abre su scope, con su DbContext y su
/// transacción, así dos pedidos en paralelo se comportan como dos hosts sobre la misma base.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ArcaAccessTicketProviderTests(ApiFactory factory) : IDisposable
{
    private const string Wsfe = "wsfe";

    private readonly FakeArcaCertificateAuthority authority = new();

    [Fact]
    public async Task The_first_request_logs_in_once_and_the_next_reuses_the_encrypted_ticket()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        try
        {
            var first = Assert.IsType<ArcaTicketOutcome.Ready>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            var second = Assert.IsType<ArcaTicketOutcome.Ready>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));

            Assert.Equal(1, arca.Calls("loginCms", Wsfe));
            Assert.Equal((first.Token, first.Sign), (second.Token, second.Sign));
            Assert.Equal(factory.Clock.GetUtcNow().UtcDateTime.AddHours(12), first.ExpiresAtUtc, TimeSpan.FromSeconds(1));
            var row = await FindTicketAsync(certificate);
            Assert.NotNull(row?.ProtectedCredentials);
            Assert.DoesNotContain(first.Token, row.ProtectedCredentials, StringComparison.Ordinal);
            Assert.Equal(first.ExpiresAtUtc, row.ExpiresAtUtc);
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task Ten_warm_ticket_reads_share_redis_without_sql_or_plain_credentials()
    {
        var ct = TestContext.Current.CancellationToken;
        var prefix = $"wsaa-tests:{Guid.CreateVersion7():N}";
        await using var firstHost = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        await using var secondHost = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        var firstProvider = firstHost.Services.GetRequiredService<IArcaAccessTicketProvider>();
        var secondProvider = secondHost.Services.GetRequiredService<IArcaAccessTicketProvider>();
        var service = ArcaPersistenceScenario.Invoicing;
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        try
        {
            var ready = Assert.IsType<ArcaTicketOutcome.Ready>(await firstProvider.GetAsync(certificate, service, ct));
            Assert.Equal(ready, await secondProvider.GetAsync(certificate, service, ct));

            using (var sql = factory.CaptureSqlCommands())
            {
                for (var request = 0; request < 10; request++)
                {
                    var provider = request % 2 == 0 ? firstProvider : secondProvider;
                    Assert.Equal(ready, await provider.GetAsync(certificate, service, ct));
                }
                sql.AssertMaxCommands(0);
            }

            Assert.Equal(1, firstHost.Services.GetRequiredService<FakeArca>().Calls("loginCms", Wsfe));
            Assert.Equal(0, secondHost.Services.GetRequiredService<FakeArca>().Calls("loginCms", Wsfe));

            var connection = secondHost.Services.GetRequiredService<IConnectionMultiplexer>();
            var database = connection.GetDatabase();
            var server = connection.GetServer(connection.GetEndPoints().Single());
            List<RedisKey> keys = [];
            await foreach (var key in server.KeysAsync(database.Database, $"{prefix}:v1:{{arca:ticket:*}}:data").WithCancellation(ct))
            {
                keys.Add(key);
            }
            var raw = (string?)await database.StringGetAsync(Assert.Single(keys));
            Assert.NotNull(raw);
            Assert.DoesNotContain(ready.Token, raw, StringComparison.Ordinal);
            Assert.DoesNotContain(ready.Sign, raw, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Token\"", raw, StringComparison.Ordinal);
            Assert.DoesNotContain("\"Sign\"", raw, StringComparison.Ordinal);
            using var document = JsonDocument.Parse(raw);
            var stored = await FindTicketAsync(certificate);
            Assert.NotNull(stored?.ProtectedCredentials);
            Assert.Equal(stored.ProtectedCredentials, document.RootElement.GetProperty("Value").GetProperty("ProtectedCredentials").GetString());
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task With_redis_stopped_a_valid_ticket_comes_from_one_read_without_advisory_locks()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(ct);
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:cache", redis.GetConnectionString())
            .UseSetting("Caching:KeyPrefix", $"wsaa-tests:{Guid.CreateVersion7():N}"));
        var provider = host.Services.GetRequiredService<IArcaAccessTicketProvider>();
        var service = ArcaPersistenceScenario.Invoicing;
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        try
        {
            var ready = Assert.IsType<ArcaTicketOutcome.Ready>(await provider.GetAsync(certificate, service, ct));
            await redis.StopAsync(ct);

            using var sql = factory.CaptureSqlCommands();
            Assert.Equal(ready, await provider.GetAsync(certificate, service, ct));

            Assert.DoesNotContain(sql.Commands, command => command.CommandText.Contains("pg_advisory_xact_lock", StringComparison.OrdinalIgnoreCase));
            var read = Assert.Single(sql.Commands);
            Assert.Contains("ArcaAccessTickets", read.CommandText, StringComparison.Ordinal);
            Assert.Equal(1, host.Services.GetRequiredService<FakeArca>().Calls("loginCms", Wsfe));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    // H8: whoever asked giving up (a preview cancelled while the ticket is asked for) does not lose the ticket: the request to the
    // WSAA keeps its own deadline, the ticket is saved, and the next one takes it without logging in again.
    [Fact]
    public async Task Giving_up_while_the_ticket_is_asked_for_does_not_lose_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        try
        {
            arca.Hold();
            using var preview = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var asking = Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, preview.Token);
            await WaitUntilAsync(() => arca.Calls("loginCms", Wsfe) == 1);
            await preview.CancelAsync();
            arca.Release();

            Assert.IsType<ArcaTicketOutcome.Ready>(await asking);
            Assert.IsType<ArcaTicketOutcome.Ready>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.Equal(1, arca.Calls("loginCms", Wsfe));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task Two_hosts_asking_at_once_log_in_once_and_share_the_token()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        try
        {
            arca.Hold();
            var first = Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct);
            await WaitUntilAsync(() => arca.Calls("loginCms", Wsfe) == 1);
            var second = Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct);
            // El segundo encuentra la reserva del primero y espera con el reloj del sistema.
            await Task.Delay(TimeSpan.FromMilliseconds(300), ct);
            arca.Release();
            var firstReady = Assert.IsType<ArcaTicketOutcome.Ready>(await first);
            await AdvanceUntilAsync(second);
            var secondReady = Assert.IsType<ArcaTicketOutcome.Ready>(await second);

            Assert.Equal(1, arca.Calls("loginCms", Wsfe));
            Assert.Equal(firstReady.Token, secondReady.Token);
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task An_already_authenticated_answer_blocks_the_service_for_the_environment_window()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        var window = factory.Services.GetRequiredService<IOptions<ArcaOptions>>().Value.Testing.TicketRetryWindow;
        try
        {
            arca.Fail(Wsfe, FakeArcaFailure.AlreadyAuthenticated);
            var nowUtc = factory.Clock.GetUtcNow().UtcDateTime;

            var blocked = Assert.IsType<ArcaTicketOutcome.Blocked>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            var again = Assert.IsType<ArcaTicketOutcome.Blocked>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));

            Assert.Equal(nowUtc + window, blocked.UntilUtc);
            Assert.Equal(blocked.UntilUtc, again.UntilUtc);
            Assert.Equal(1, arca.Calls("loginCms", Wsfe));
            Assert.Equal(blocked.UntilUtc, (await FindTicketAsync(certificate))?.BlockedUntilUtc);
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task A_not_authorized_answer_is_returned_and_the_next_request_tries_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        try
        {
            arca.Fail(Wsfe, FakeArcaFailure.NotAuthorized);

            Assert.IsType<ArcaTicketOutcome.NotAuthorized>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.IsType<ArcaTicketOutcome.Ready>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.Equal(2, arca.Calls("loginCms", Wsfe));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task A_503_is_unavailable_and_releases_the_lease()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        try
        {
            arca.Fail(Wsfe, FakeArcaFailure.ServiceUnavailable);

            Assert.IsType<ArcaTicketOutcome.Unavailable>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.IsType<ArcaTicketOutcome.Ready>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.Equal(2, arca.Calls("loginCms", Wsfe));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task A_timeout_is_unavailable_and_releases_the_lease()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        var timeout = factory.Services.GetRequiredService<IOptions<ArcaOptions>>().Value.RequestTimeout;
        try
        {
            arca.Fail(Wsfe, FakeArcaFailure.Hang);
            var pending = Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct);
            await WaitUntilAsync(() => arca.Calls("loginCms", Wsfe) == 1);
            factory.Clock.Advance(timeout + TimeSpan.FromSeconds(1));

            Assert.IsType<ArcaTicketOutcome.Unavailable>(await pending);
            Assert.IsType<ArcaTicketOutcome.Ready>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.Equal(2, arca.Calls("loginCms", Wsfe));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task By_delegation_a_ticket_that_includes_the_company_is_ready()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        arca.Relations = [ArcaPersistenceScenario.PlatformCuit, ArcaPersistenceScenario.Cuit];
        var certificate = await ArcaPersistenceScenario.AddDelegatedCertificateAsync(factory, authority);
        try
        {
            Assert.IsType<ArcaTicketOutcome.Ready>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.IsType<ArcaTicketOutcome.Ready>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.Equal(1, arca.Calls("loginCms", Wsfe));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task By_delegation_a_ticket_without_the_company_is_not_delegated_and_is_renewed_once_when_asked_again()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        arca.Relations = [ArcaPersistenceScenario.PlatformCuit];
        var certificate = await ArcaPersistenceScenario.AddDelegatedCertificateAsync(factory, authority);
        try
        {
            Assert.IsType<ArcaTicketOutcome.NotDelegated>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.Equal(1, arca.Calls("loginCms", Wsfe));

            // Todavía no llegó: el ticket guardado se renueva una vez y el nuevo tampoco la incluye.
            Assert.IsType<ArcaTicketOutcome.NotDelegated>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.Equal(2, arca.Calls("loginCms", Wsfe));

            // La plataforma aceptó y asignó: el próximo pedido renueva y ya la incluye.
            arca.Relations = [ArcaPersistenceScenario.PlatformCuit, ArcaPersistenceScenario.Cuit];
            Assert.IsType<ArcaTicketOutcome.Ready>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.Equal(3, arca.Calls("loginCms", Wsfe));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task By_delegation_renewing_a_stale_ticket_respects_the_window_of_arca()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        arca.Relations = [ArcaPersistenceScenario.PlatformCuit];
        var certificate = await ArcaPersistenceScenario.AddDelegatedCertificateAsync(factory, authority);
        try
        {
            Assert.IsType<ArcaTicketOutcome.NotDelegated>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            arca.Fail(Wsfe, FakeArcaFailure.AlreadyAuthenticated);

            Assert.IsType<ArcaTicketOutcome.Blocked>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.IsType<ArcaTicketOutcome.Blocked>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Invoicing, ct));
            Assert.Equal(2, arca.Calls("loginCms", Wsfe));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task A_service_the_company_does_not_delegate_ignores_the_relations()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = Arca();
        arca.Relations = [ArcaPersistenceScenario.PlatformCuit];
        var certificate = await ArcaPersistenceScenario.AddDelegatedCertificateAsync(factory, authority);
        try
        {
            Assert.IsType<ArcaTicketOutcome.Ready>(await Provider().GetAsync(certificate, ArcaPersistenceScenario.Registry, ct));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    public void Dispose() => authority.Dispose();

    private FakeArca Arca()
    {
        var arca = factory.Services.GetRequiredService<FakeArca>();
        arca.Reset();
        return arca;
    }

    private IArcaAccessTicketProvider Provider() => factory.Services.GetRequiredService<IArcaAccessTicketProvider>();

    private Task<ArcaTicketRow?> FindTicketAsync(ArcaCertificateRef certificate) => factory.ExecuteScopeAsync(services =>
        services.GetRequiredService<IArcaConnectionReader>().FindTicketAsync(certificate.Id, ArcaPersistenceScenario.Invoicing, TestContext.Current.CancellationToken));

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++) await Task.Delay(25, TestContext.Current.CancellationToken);
        Assert.True(condition());
    }

    /// <summary>Adelanta el reloj de a medio segundo, lo que espera el proveedor entre reservas, hasta que el pedido termina.</summary>
    private async Task AdvanceUntilAsync(Task pending)
    {
        for (var attempt = 0; attempt < 40 && !pending.IsCompleted; attempt++)
        {
            factory.Clock.Advance(TimeSpan.FromMilliseconds(500));
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }
}
