using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Arca;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Infrastructure.Modules.Arca;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Connection;

[Collection(ApiTestGroup.Name)]
public sealed class ArcaAccessTicketCacheWindowTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_cached_blocked_renewal_keeps_the_previous_ticket_usable_until_its_expiry()
    {
        using var authority = new FakeArcaCertificateAuthority();
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var prefix = $"wsaa-window-tests:{Guid.CreateVersion7():N}";
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix)
            .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock))));
        var provider = host.Services.GetRequiredService<IArcaAccessTicketProvider>();
        var arca = host.Services.GetRequiredService<FakeArca>();
        var settings = host.Services.GetRequiredService<IOptions<ArcaOptions>>().Value;
        var service = ArcaPersistenceScenario.Invoicing;
        var certificate = await ArcaPersistenceScenario.AddActiveCertificateAsync(factory, authority);
        try
        {
            var previous = Assert.IsType<ArcaTicketOutcome.Ready>(await provider.GetAsync(certificate, service, Ct));
            Assert.Equal(previous, await provider.GetAsync(certificate, service, Ct));
            var usable = TimeSpan.FromTicks(Math.Min(settings.TicketMargin.Ticks, settings.Testing.TicketRetryWindow.Ticks) / 2);
            clock.Advance(previous.ExpiresAtUtc - clock.GetUtcNow().UtcDateTime - usable);
            arca.Fail(FakeArca.InvoicingService, FakeArcaFailure.AlreadyAuthenticated);
            Assert.Equal(previous, await provider.GetAsync(certificate, service, Ct));

            await using var scope = host.Services.CreateAsyncScope();
            var connection = scope.ServiceProvider.GetRequiredService<IArcaConnectionReader>();
            var row = await connection.FindTicketAsync(certificate.Id, service, Ct);
            Assert.True(row?.BlockedUntilUtc > previous.ExpiresAtUtc);

            using var sql = factory.CaptureSqlCommands();
            Assert.Equal(previous, await provider.GetAsync(certificate, service, Ct));
            clock.Advance(usable + TimeSpan.FromSeconds(1));
            var blocked = Assert.IsType<ArcaTicketOutcome.Blocked>(await provider.GetAsync(certificate, service, Ct));

            Assert.Equal(row?.BlockedUntilUtc, blocked.UntilUtc);
            Assert.DoesNotContain(sql.Commands, command => command.CommandText.Contains("pg_advisory_xact_lock", StringComparison.OrdinalIgnoreCase));
            Assert.Equal(2, arca.Calls("loginCms", FakeArca.InvoicingService));
        }
        finally
        {
            await ArcaPersistenceScenario.RemoveConnectionAsync(factory);
        }
    }
}
