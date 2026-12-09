using System.Data.Common;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Arca;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Domain.Modules.Arca;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Connection;

[Collection(ApiTestGroup.Name)]
public sealed class ArcaAccessTicketPostCommitTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cached_ticket_missing_the_company_does_not_renew_a_corrected_ticket_with_the_same_expiry()
    {
        using var authority = new FakeArcaCertificateAuthority();
        var prefix = $"wsaa-delegation-tests:{Guid.CreateVersion7():N}";
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        var provider = host.Services.GetRequiredService<IArcaAccessTicketProvider>();
        var cache = host.Services.GetRequiredService<IArcaAccessTicketCache>();
        var arca = host.Services.GetRequiredService<FakeArca>();
        arca.Relations = [ArcaPersistenceScenario.PlatformCuit];
        var service = ArcaPersistenceScenario.Invoicing;
        var certificate = await ArcaPersistenceScenario.AddDelegatedCertificateAsync(factory, authority);
        try
        {
            Assert.IsType<ArcaTicketOutcome.NotDelegated>(await provider.GetAsync(certificate, service, Ct));
            var stale = await cache.FindAsync(certificate.Id, service, Ct);
            var redis = host.Services.GetRequiredService<IConnectionMultiplexer>();
            var database = redis.GetDatabase();
            var key = await FindTicketKeyAsync(redis, prefix);
            var previousEntry = await database.StringGetAsync(key);
            Assert.True(previousEntry.HasValue);

            arca.Relations = [ArcaPersistenceScenario.PlatformCuit, ArcaPersistenceScenario.Cuit];
            var ready = Assert.IsType<ArcaTicketOutcome.Ready>(await provider.GetAsync(certificate, service, Ct));
            Assert.Equal(stale?.ExpiresAtUtc, ready.ExpiresAtUtc);

            // Simulate an old entry surviving an unavailable post-commit Redis invalidation.
            await database.StringSetAsync(key, previousEntry, TimeSpan.FromMinutes(1));

            Assert.Equal(ready, await provider.GetAsync(certificate, service, Ct));
            Assert.Equal(2, arca.Calls("loginCms", FakeArca.InvoicingService));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task Replacing_the_connection_discards_tickets_even_for_services_no_longer_chosen()
    {
        using var authority = new FakeArcaCertificateAuthority();
        var prefix = $"wsaa-replace-tests:{Guid.CreateVersion7():N}";
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        var provider = host.Services.GetRequiredService<IArcaAccessTicketProvider>();
        var service = ArcaServiceCode.Create("wscdc")!.Value;
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        try
        {
            var ticket = Assert.IsType<ArcaTicketOutcome.Ready>(await provider.GetAsync(certificate, service, Ct));
            Assert.Equal(ticket, await provider.GetAsync(certificate, service, Ct));
            var redis = host.Services.GetRequiredService<IConnectionMultiplexer>();
            var database = redis.GetDatabase();
            var key = await FindTicketKeyAsync(redis, prefix);
            var entry = await database.StringGetAsync(key);
            Assert.True(entry.HasValue);

            await using var scope = host.Services.CreateAsyncScope();
            var reader = scope.ServiceProvider.GetRequiredService<IArcaConnectionReader>();
            var connections = scope.ServiceProvider.GetRequiredService<IArcaConnectionService>();
            var previous = Assert.IsType<ArcaConnectionRow>(await reader.FindAsync(Ct));
            Assert.DoesNotContain(service.Value, previous.EnabledServices);
            var conflict = await connections.ReplaceAsync(ArcaPersistenceScenario.Cuit, ArcaEnvironment.Testing, "reemplazo", [],
                previous.Revision - 1, ArcaAccessMode.CompanyCertificate, Ct);
            Assert.Equal(ArcaConnectionErrors.RevisionConflict, conflict.Error);
            Assert.Equal(entry, await database.StringGetAsync(key));

            var replaced = await connections.ReplaceAsync(ArcaPersistenceScenario.Cuit, ArcaEnvironment.Testing, "reemplazo", [],
                previous.Revision, ArcaAccessMode.CompanyCertificate, Ct);
            Assert.True(replaced.IsSuccess);
            var current = Assert.IsType<ArcaConnectionRow>(await reader.FindAsync(Ct));
            Assert.NotEqual(previous.Id, current.Id);
            Assert.NotEqual(certificate.Id, Assert.Single(current.Certificates).Id);
            Assert.Null(await reader.FindTicketAsync(certificate.Id, service, Ct));
            Assert.False(await database.KeyExistsAsync(key));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    [Fact]
    public async Task The_ticket_is_invalidated_after_commit_even_if_the_caller_is_cancelled()
    {
        using var authority = new FakeArcaCertificateAuthority();
        using var caller = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var gate = new PauseBeforeCommit(caller);
        var prefix = $"wsaa-commit-tests:{Guid.CreateVersion7():N}";
        await using var readerHost = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        await using var writerHost = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix)
            .ConfigureTestServices(services => services.AddDbContext<ApplicationDbContext>((_, options) => options.AddInterceptors(gate))));
        var reader = readerHost.Services.GetRequiredService<IArcaAccessTicketProvider>();
        var service = ArcaPersistenceScenario.Invoicing;
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        try
        {
            var previous = Assert.IsType<ArcaTicketOutcome.Ready>(await reader.GetAsync(certificate, service, Ct));
            Assert.Equal(previous, await reader.GetAsync(certificate, service, Ct));
            var connection = readerHost.Services.GetRequiredService<IConnectionMultiplexer>();
            var redis = connection.GetDatabase();
            var key = await FindTicketKeyAsync(connection, prefix);
            var previousEntry = await redis.StringGetAsync(key);
            Assert.True(previousEntry.HasValue);

            await using var scope = writerHost.Services.CreateAsyncScope();
            var store = scope.ServiceProvider.GetRequiredService<IArcaAccessTicketStore>();
            var protector = scope.ServiceProvider.GetRequiredService<IArcaCredentialService>();
            var owner = Guid.CreateVersion7();
            var lease = await store.LeaseAsync(certificate.Id, service, owner, TimeSpan.Zero, TimeSpan.FromMinutes(1),
                previous.ExpiresAtUtc, Ct);
            Assert.Equal(ArcaTicketLease.Acquired, lease.Lease);
            var nextExpiry = previous.ExpiresAtUtc.AddMinutes(1);
            var protectedCredentials = protector.ProtectTicket(certificate.ConnectionId, certificate.Id, service, "next-ticket", "next-sign");
            var updating = store.StoreAsync(certificate.Id, service, owner, protectedCredentials, nextExpiry, caller.Token);

            bool updated;
            try
            {
                await gate.TransactionIsCommitting.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
                Assert.Equal(previousEntry, await redis.StringGetAsync(key));
                using var observe = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                observe.CancelAfter(TimeSpan.FromSeconds(5));
                Assert.Equal(previous, await reader.GetAsync(certificate, service, observe.Token));
            }
            finally
            {
                gate.AllowCommit.TrySetResult();
                updated = await updating.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            }

            Assert.True(updated);
            Assert.True(caller.IsCancellationRequested);
            Assert.False(await redis.KeyExistsAsync(key));
            var current = Assert.IsType<ArcaTicketOutcome.Ready>(await reader.GetAsync(certificate, service, Ct));
            Assert.Equal(("next-ticket", "next-sign", nextExpiry), (current.Token, current.Sign, current.ExpiresAtUtc));
            Assert.Equal(1, readerHost.Services.GetRequiredService<FakeArca>().Calls("loginCms", FakeArca.InvoicingService));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }

    private static async Task<RedisKey> FindTicketKeyAsync(IConnectionMultiplexer connection, string prefix)
    {
        var database = connection.GetDatabase();
        var redis = connection.GetServer(connection.GetEndPoints().Single());
        List<RedisKey> keys = [];
        await foreach (var key in redis.KeysAsync(database.Database, $"{prefix}:v1:{{arca:ticket:*}}:data").WithCancellation(Ct))
        {
            keys.Add(key);
        }
        return Assert.Single(keys);
    }

    private sealed class PauseBeforeCommit(CancellationTokenSource caller) : DbTransactionInterceptor
    {
        public TaskCompletionSource TransactionIsCommitting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource AllowCommit { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (cancellationToken == caller.Token)
            {
                TransactionIsCommitting.TrySetResult();
                await AllowCommit.Task.WaitAsync(cancellationToken);
            }
            return result;
        }

        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken == caller.Token) caller.Cancel();
            return Task.CompletedTask;
        }
    }
}
