using System.Data.Common;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Domain.Settings;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Settings;

[Collection(ApiTestGroup.Name)]
public sealed class SystemSettingsReaderTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly RedisCacheKey SnapshotKey = new("settings:snapshot:v1");

    [Fact]
    public async Task Registration_presentation_and_branding_share_one_redis_snapshot()
    {
        await using var mode = await RegistrationModeScope.SetAsync(factory, RegistrationMode.InviteOnly);
        await using var branding = await SystemSettingsScope.ChangeAsync(factory, new SystemBranding("Snapshot RD6", "Avisos RD6"));

        using (var sql = factory.CaptureSqlCommands())
        {
            Assert.Equal(RegistrationMode.InviteOnly, await ReadModeAsync());
            await factory.ExecuteScopeAsync(async services =>
            {
                var reader = services.GetRequiredService<ISystemSettingsReader>();
                Assert.Equal("Snapshot RD6", (await reader.FindPresentationAsync(Ct)).Brand.AppName);
                var brand = await reader.FindBrandingAsync(Ct);
                Assert.Equal("Snapshot RD6", brand.AppName);
                Assert.Equal("Avisos RD6", brand.EmailSenderName);
            });
            Assert.Single(sql.Commands);
        }

        var (redis, key) = SnapshotEntry(factory.Services);
        Assert.False((await redis.StringGetAsync(key)).IsNull);
        var ttl = Assert.IsType<TimeSpan>(await redis.KeyTimeToLiveAsync(key));
        Assert.InRange(ttl, TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task A_committed_update_discards_the_shared_snapshot_even_if_the_caller_is_cancelled()
    {
        await using var mode = await RegistrationModeScope.SetAsync(factory, RegistrationMode.InviteOnly);
        Assert.Equal(RegistrationMode.InviteOnly, await ReadModeAsync());
        var (redis, key) = SnapshotEntry(factory.Services);
        var before = await redis.StringGetAsync(key);
        var expectedRevision = await factory.ExecuteDbContextAsync(db => db.SystemSettings.AsNoTracking()
            .Select(settings => settings.Revision).SingleAsync(Ct));

        using var cancelledAfterCommit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var cancelOnCommit = new CancelOnCommit(cancelledAfterCommit);
        await using var writer = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddDbContext<ApplicationDbContext>((_, options) => options.AddInterceptors(cancelOnCommit))));
        await using var scope = writer.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<ISystemSettingsService>();

        var conflict = await service.UpdateSectionAsync(
            new UpdateSystemSettingsSectionRequest(expectedRevision + 1, RegistrationMode: RegistrationMode.Open), Ct);
        Assert.Equal(SettingsErrors.RevisionConflict, conflict.Error);
        Assert.Equal(before, await redis.StringGetAsync(key));

        var updated = await service.UpdateSectionAsync(
            new UpdateSystemSettingsSectionRequest(expectedRevision, RegistrationMode: RegistrationMode.Open), cancelledAfterCommit.Token);
        Assert.True(cancelledAfterCommit.IsCancellationRequested);
        Assert.True(updated.IsSuccess);
        Assert.False(before.IsNull);
        Assert.False(await redis.KeyExistsAsync(key));
        Assert.Equal(RegistrationMode.Open, await ReadModeAsync());
    }

    [Fact]
    public async Task The_registration_mode_is_cached_until_it_is_invalidated()
    {
        // Al salir del scope, la fila y el caché vuelven a como estaban (el arnés arranca en Open).
        await using var mode = await RegistrationModeScope.SetAsync(factory, RegistrationMode.InviteOnly);
        Assert.Equal(RegistrationMode.InviteOnly, await ReadModeAsync());

        // Se cambia la fila por afuera del panel: el lector sigue devolviendo lo que tiene cacheado.
        await UpdateRowAsync(RegistrationMode.Open);
        Assert.Equal(RegistrationMode.InviteOnly, await ReadModeAsync());

        await InvalidateAsync();

        Assert.Equal(RegistrationMode.Open, await ReadModeAsync());
    }

    /// <summary>
    /// La fábrica del caché lee en su propio scope, con otra conexión: un cambio que quien lee todavía no confirmó no se
    /// cachea. La fábrica usa el scope del adaptador y respeta su cancelación; sobre el contexto de quien llama correría
    /// adentro de su transacción, con sus locks, y podría dejar un valor que luego se deshace.
    /// </summary>
    [Fact]
    public async Task The_cache_factory_reads_on_its_own_connection_and_never_caches_an_uncommitted_mode()
    {
        // Al salir del scope, la fila y el caché vuelven a como estaban; SetAsync ya dejó el caché vacío.
        await using var mode = await RegistrationModeScope.SetAsync(factory, RegistrationMode.InviteOnly);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var reader = scope.ServiceProvider.GetRequiredService<ISystemSettingsReader>();

        // Quien lee tiene una transacción abierta con un cambio sin confirmar, como un límite a mitad de camino.
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);
        var settings = await db.SystemSettings.SingleAsync(Ct);
        Assert.True(settings.Update(null, null, null, RegistrationMode.Open).IsSuccess);
        await db.SaveChangesAsync(Ct);

        var read = await reader.FindRegistrationModeAsync(Ct);
        await transaction.RollbackAsync(Ct);

        Assert.Equal(RegistrationMode.InviteOnly, read);
        Assert.Equal(RegistrationMode.InviteOnly, await ReadModeAsync());
    }

    private Task<RegistrationMode> ReadModeAsync() =>
        factory.ExecuteScopeAsync(services =>
            services.GetRequiredService<ISystemSettingsReader>().FindRegistrationModeAsync(Ct));

    private Task UpdateRowAsync(RegistrationMode mode) =>
        factory.ExecuteDbContextAsync(async dbContext =>
        {
            var settings = await dbContext.SystemSettings.SingleAsync(Ct);
            Assert.True(settings.Update(null, null, null, mode).IsSuccess);
            await dbContext.SaveChangesAsync(Ct);
        });

    private static (IDatabase Redis, RedisKey Key) SnapshotEntry(IServiceProvider services) =>
        (services.GetRequiredService<IConnectionMultiplexer>().GetDatabase(),
            SnapshotKey.DataKey(services.GetRequiredService<IOptions<RedisCacheOptions>>().Value.KeyPrefix));

    private sealed class CancelOnCommit(CancellationTokenSource caller) : DbTransactionInterceptor
    {
        public override Task TransactionCommittedAsync(DbTransaction transaction, TransactionEndEventData eventData,
            CancellationToken cancellationToken = default)
        {
            if (cancellationToken == caller.Token) caller.Cancel();
            return Task.CompletedTask;
        }
    }

    private Task InvalidateAsync() =>
        factory.ExecuteScopeAsync(services => services.GetRequiredService<ISystemSettingsCache>().InvalidateAsync(Ct));
}
