using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Delivery;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// ADR 0039 (MW3) sobre Wolverine, PostgreSQL, Redis y Meta simulado para el acceso por WhatsApp:
/// (1) código de ingreso e invitación salen al confirmar, y un rollback no manda nada;
/// (2) falla transitoria de Meta reprograma sin duplicar, rechazo definitivo cierra fallido y respuesta incierta deja la invitación
/// incierta sin reenviar nunca;
/// (3) un código cuyo reintento cae después de su vencimiento se descarta como vencido y no sale tarde;
/// (4) si el host se apaga antes del POST a Meta (esperando la lease de Redis), el envío vuelve a pendiente y el arranque siguiente lo
/// manda una sola vez.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppAccessWolverineTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_login_code_and_an_invitation_go_out_on_commit_and_a_rollback_sends_nothing()
    {
        var loginPhone = TestPhones.Unique();
        var invitedPhone = TestPhones.Unique();
        var invitedWaId = MetaWebhook.UniqueWaMessageId();
        var loginWaId = MetaWebhook.UniqueWaMessageId();
        var attempts = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        using var meta = new RoutingMetaHandler(to =>
        {
            attempts.AddOrUpdate(to, 1, (_, previous) => previous + 1);
            return FakeMetaHandler.Success(MatchesPhone(to, invitedPhone) ? invitedWaId : loginWaId);
        });
        await using var host = await HostAsync(meta);
        using var client = host.Api.CreateClient();

        var rolledBackPhone = TestPhones.Unique();
        await using (var scope = host.Api.Services.CreateAsyncScope())
        {
            var failed = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
            {
                Assert.True(await scope.ServiceProvider.GetRequiredService<IWhatsAppSendQueue>()
                    .TryEnqueueAsync(new WhatsAppLoginCodeMessage(rolledBackPhone, "es", "123456"), token));
                return Result.Failure(UserErrors.NotFound);
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(failed.IsFailure);
        }

        using var codeResponse = await client.PostAsJsonAsync(
            "/account/login-code/whatsapp",
            new { number = loginPhone.Value },
            Ct);
        Assert.Equal(HttpStatusCode.Accepted, codeResponse.StatusCode);

        var adminId = await host.CreateAdminAsync();
        var userId = await CreateInvitedUserAsync(client, adminId, invitedPhone, "Laura Ríos");

        await WaitUntilAsync(async () =>
            AttemptsFor(attempts, loginPhone) == 1
            && AttemptsFor(attempts, invitedPhone) == 1
            && (await host.RowsAsync()).Count == 0
            && await host.InvitationProviderIdAsync(userId) is not null);

        Assert.Equal(0, AttemptsFor(attempts, rolledBackPhone));
        Assert.Equal(invitedWaId, await host.InvitationProviderIdAsync(userId));
    }

    [Fact]
    public async Task A_transient_meta_failure_reschedules_without_duplicating_a_permanent_one_closes_and_an_uncertain_post_never_resends()
    {
        var transientPhone = TestPhones.Unique();
        var permanentPhone = TestPhones.Unique();
        var uncertainPhone = TestPhones.Unique();
        var attempts = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);

        var transientWaId = MetaWebhook.UniqueWaMessageId();
        using var meta = new RoutingMetaHandler(to =>
        {
            var attempt = attempts.AddOrUpdate(to, 1, (_, count) => count + 1);

            if (MatchesPhone(to, transientPhone))
            {
                return attempt == 1
                    ? FakeMetaHandler.Error(HttpStatusCode.TooManyRequests, 131056)
                    : FakeMetaHandler.Success(transientWaId);
            }

            if (MatchesPhone(to, permanentPhone))
            {
                return FakeMetaHandler.Error(HttpStatusCode.BadRequest, 131026);
            }

            if (MatchesPhone(to, uncertainPhone))
            {
                return FakeMetaHandler.Json(HttpStatusCode.BadGateway, "<html>Bad gateway</html>");
            }

            return FakeMetaHandler.Success(MetaWebhook.UniqueWaMessageId());
        });

        await using var host = await HostAsync(meta, realTime: true, retryDelaySeconds: 6);
        using var client = host.Api.CreateClient();
        var adminId = await host.CreateAdminAsync();

        var transientUser = await CreateInvitedUserAsync(client, adminId, transientPhone, "Ana");
        var permanentUser = await CreateInvitedUserAsync(client, adminId, permanentPhone, "Beto");
        var uncertainUser = await CreateInvitedUserAsync(client, adminId, uncertainPhone, "Carla");

        await WaitUntilAsync(
            async () => (await host.RowsAsync()).Count == 0
                && AttemptsFor(attempts, transientPhone) == 2
                && await host.InvitationProviderIdAsync(transientUser) == transientWaId,
            patience: TimeSpan.FromSeconds(25));

        Assert.Equal(2, AttemptsFor(attempts, transientPhone));
        Assert.Equal(transientWaId, await host.InvitationProviderIdAsync(transientUser));

        Assert.Equal(1, AttemptsFor(attempts, permanentPhone));
        Assert.Equal("Failed", await InvitationStatusAsync(client, adminId, permanentUser));

        Assert.Equal(1, AttemptsFor(attempts, uncertainPhone));
        Assert.Equal("Uncertain", await InvitationStatusAsync(client, adminId, uncertainUser));
    }

    [Fact]
    public async Task A_login_code_whose_retry_falls_after_its_expiry_is_dropped_and_never_sent_late()
    {
        var codePhone = TestPhones.Unique();
        var attempts = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var shouldFail = true;
        using var meta = new RoutingMetaHandler(to =>
        {
            attempts.AddOrUpdate(to, 1, (_, count) => count + 1);
            return Volatile.Read(ref shouldFail)
                ? FakeMetaHandler.Error(HttpStatusCode.InternalServerError, 131000)
                : FakeMetaHandler.Success(MetaWebhook.UniqueWaMessageId());
        });

        // El código vence al minuto (LifetimeMinutes = 1) y el primer reintento caería al minuto (RetryDelaySeconds = 60): se descarta.
        await using var host = await HostAsync(meta, retryDelaySeconds: 60, codeLifetimeMinutes: 1);
        using var client = host.Api.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/account/login-code/whatsapp",
            new { number = codePhone.Value },
            Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        await WaitUntilAsync(async () => AttemptsFor(attempts, codePhone) == 1 && (await host.RowsAsync()).Count == 0);

        Volatile.Write(ref shouldFail, false);
        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await Task.Delay(300, Ct);

        Assert.Equal(1, AttemptsFor(attempts, codePhone));
    }

    [Fact]
    public async Task When_the_host_stops_before_the_post_to_meta_the_delivery_returns_to_pending_and_the_next_startup_sends_it_once()
    {
        var phone = TestPhones.Unique();
        var connection = factory.NewDatabaseConnectionString("wa_access_stop");
        await ApiFactory.CreateSchemaAsync(connection, Ct);

        try
        {
            var firstMeta = new FakeMetaHandler(_ => FakeMetaHandler.Success(MetaWebhook.UniqueWaMessageId()));
            var acquiring = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await using (var first = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", connection)
                .UseSetting("WhatsApp:ProcessAccessInBackground", "true")
                .ConfigureTestServices(services =>
                {
                    // As the second host: the collection's fake clock only moves when a test advances it, so late in a long run a
                    // code issued with it is already expired for the real clock and is dropped instead of sent.
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(TimeProvider.System);
                    services.AddHttpClient(WhatsAppInfrastructureRegistration.HttpClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => firstMeta);
                    services.Replace(ServiceDescriptor.Singleton<IWhatsAppDispatchCoordinator>(
                        new BlockingWhatsAppDispatchCoordinator(acquiring)));
                    services.RemoveAll<IWhatsAppSendQueue>();
                    services.AddScoped<IWhatsAppSendQueue>(provider => provider.GetRequiredService<WhatsAppSendQueue>());
                })))
            {
                await first.Services.SeedDatabaseAsync(Ct);

                using var client = first.CreateClient();
                using var response = await client.PostAsJsonAsync(
                    "/account/login-code/whatsapp",
                    new { number = phone.Value },
                    Ct);
                Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

                // Hold the in-flight turn acquisition until this host begins shutting down.
                await acquiring.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
                Assert.NotNull(Assert.Single(await RowsAsync(connection)).ClaimedAtUtc);
                Assert.Equal(0, firstMeta.Calls);
            }

            Assert.Equal(0, firstMeta.Calls);
            var pending = Assert.Single(await RowsAsync(connection));
            Assert.Equal(((DateTime?)null, (DateTime?)null), (pending.ClaimedAtUtc, pending.AvailableAtUtc));

            var secondMeta = new FakeMetaHandler(_ => FakeMetaHandler.Success(MetaWebhook.UniqueWaMessageId()));
            await using var second = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", connection)
                .UseSetting("WhatsApp:ProcessAccessInBackground", "true")
                .ConfigureTestServices(services =>
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(TimeProvider.System);
                    services.AddHttpClient(WhatsAppInfrastructureRegistration.HttpClientName)
                        .ConfigurePrimaryHttpMessageHandler(() => secondMeta);
                    services.RemoveAll<IWhatsAppSendQueue>();
                    services.AddScoped<IWhatsAppSendQueue>(provider => provider.GetRequiredService<WhatsAppSendQueue>());
                }));
            _ = second.Server;

            await WaitUntilAsync(
                async () => secondMeta.Calls == 1 && (await RowsAsync(connection)).Count == 0,
                patience: TimeSpan.FromSeconds(20));

            Assert.Equal(1, secondMeta.Calls);
        }
        finally
        {
            await DropDatabaseAsync(connection);
        }
    }

    private sealed class RoutingMetaHandler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = await request.Content!.ReadAsStringAsync(cancellationToken);
            using var document = JsonDocument.Parse(body);
            var to = document.RootElement.GetProperty("to").GetString()!;
            return respond(to);
        }
    }

    private static bool MatchesPhone(string metaTo, PhoneNumber phone) =>
        string.Equals(metaTo, phone.Value[1..], StringComparison.Ordinal)
        || string.Equals(metaTo, phone.Value, StringComparison.Ordinal);

    private static int AttemptsFor(ConcurrentDictionary<string, int> attempts, PhoneNumber phone) =>
        attempts.Where(pair => MatchesPhone(pair.Key, phone)).Sum(pair => pair.Value);

    private static async Task<Guid> CreateInvitedUserAsync(HttpClient client, Guid adminId, PhoneNumber phone, string displayName)
    {
        using var response = await client.SendAsync(
            HttpMethod.Post,
            "/api/users",
            JsonContent.Create(new
            {
                phone = AdminUsersApi.PhoneField(phone),
                displayName,
                invitation = new { channel = "WhatsApp", consent = true },
            }),
            userId: adminId.ToString("D", CultureInfo.InvariantCulture));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.ReadJsonAsync()).GetProperty("id").GetGuid();
    }

    private static async Task<string?> InvitationStatusAsync(HttpClient client, Guid adminId, Guid userId)
    {
        using var response = await client.SendAsync(
            HttpMethod.Get,
            $"/api/users/{userId}",
            userId: adminId.ToString("D", CultureInfo.InvariantCulture));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement detail = await response.ReadJsonAsync();
        return detail.GetProperty("lastInvitation").GetProperty("deliveryStatus").GetString();
    }

    private async Task<IsolatedHost> HostAsync(
        HttpMessageHandler meta,
        bool realTime = false,
        int retryDelaySeconds = 6,
        int codeLifetimeMinutes = 10)
    {
        var connection = factory.NewDatabaseConnectionString("wa_access_wolverine");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("WhatsApp:ProcessAccessInBackground", "true")
            .UseSetting("WhatsApp:RetryDelaySeconds", retryDelaySeconds.ToString(CultureInfo.InvariantCulture))
            .UseSetting("Authentication:LoginCode:LifetimeMinutes", codeLifetimeMinutes.ToString(CultureInfo.InvariantCulture))
            .ConfigureTestServices(services =>
            {
                services.AddHttpClient(WhatsAppInfrastructureRegistration.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => meta);
                services.RemoveAll<IWhatsAppSendQueue>();
                services.AddScoped<IWhatsAppSendQueue>(provider => provider.GetRequiredService<WhatsAppSendQueue>());
                if (realTime)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(TimeProvider.System);
                }
            }));
        await api.Services.SeedDatabaseAsync(Ct);
        return new IsolatedHost(api, connection);
    }

    private static async Task<List<QueuedDelivery>> RowsAsync(string connection)
    {
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>();
        builder.UseNpgsql(connection);
        builder.UseOpenIddict<Guid>();
        await using var db = new ApplicationDbContext(builder.Options);
        return await db.Set<QueuedDelivery>()
            .AsNoTracking()
            .Where(row => row.Channel == IWhatsAppAccessRoundService.Channel)
            .ToListAsync(Ct);
    }

    private static async Task DropDatabaseAsync(string connection)
    {
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>();
        builder.UseNpgsql(connection);
        builder.UseOpenIddict<Guid>();
        await using var db = new ApplicationDbContext(builder.Options);
        await db.Database.EnsureDeletedAsync(Ct);
    }

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan? patience = null)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(patience ?? TimeSpan.FromSeconds(15));
        while (!await condition())
        {
            await Task.Delay(30, timeout.Token);
        }
    }

    private sealed class IsolatedHost(WebApplicationFactory<Program> api, string connection) : IAsyncDisposable
    {
        public WebApplicationFactory<Program> Api => api;

        public async Task<Guid> CreateAdminAsync()
        {
            await using var scope = api.Services.CreateAsyncScope();
            var services = scope.ServiceProvider;
            Guid adminId = Guid.Empty;
            await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
            {
                var users = services.GetRequiredService<IUserRepository>();
                var created = await users.CreateAsync(
                    Email.Create(TestEmails.Unique("admin")).Value,
                    phone: null,
                    phoneConfirmed: false,
                    "Admin",
                    "es",
                    ct);
                adminId = created.Id;
                await users.SetRolesAsync(adminId, [SystemRoles.Admin], ct);
                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct);
            return adminId;
        }

        public Task<List<QueuedDelivery>> RowsAsync() => WhatsAppAccessWolverineTests.RowsAsync(connection);

        public async Task<string?> InvitationProviderIdAsync(Guid userId)
        {
            await using var scope = api.Services.CreateAsyncScope();
            var invitation = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .Set<UserInvitation>()
                .AsNoTracking()
                .SingleAsync(item => item.UserId == userId, Ct);
            return invitation.ProviderMessageId;
        }

        public async ValueTask DisposeAsync()
        {
            await api.DisposeAsync();
            await DropDatabaseAsync(connection);
        }
    }
}
