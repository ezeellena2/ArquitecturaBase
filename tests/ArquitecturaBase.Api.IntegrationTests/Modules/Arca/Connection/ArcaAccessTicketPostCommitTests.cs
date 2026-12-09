using System.Data.Common;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Arca;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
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
