using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Emails;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Delivery;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Emails;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using MailKit.Security;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Emails;

/// <summary>
/// ADR 0039 (MW3) sobre Wolverine, PostgreSQL y SMTP reales/simulados:
/// (1) código de ingreso e invitación salen al confirmar, y un rollback no manda nada;
/// (2) falla SMTP transitoria reprograma sin duplicar, 5xx cierra definitivo y corte durante el cuerpo deja la invitación incierta sin
/// reenviar nunca;
/// (3) un código cuyo reintento cae después de su vencimiento se descarta como vencido y no sale tarde;
/// (4) si el host se apaga antes del cuerpo, el envío vuelve a pendiente y el arranque siguiente lo manda una sola vez.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class EmailDeliveryWolverineTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_login_code_and_an_invitation_go_out_on_commit_and_a_rollback_sends_nothing()
    {
        var sender = new CapturingEmailSender();
        await using var host = await HostAsync(sender);
        using var client = host.Api.CreateClient();

        var rolledBackTo = TestEmails.Unique("rollback");
        await using (var scope = host.Api.Services.CreateAsyncScope())
        {
            var failed = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
            {
                Assert.True(await scope.ServiceProvider.GetRequiredService<IEmailQueue>()
                    .TryEnqueueAsync(new EmailMessage(rolledBackTo, "Asunto", "<p>Hola</p>", "Hola"), token));
                return Result.Failure(UserErrors.NotFound);
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(failed.IsFailure);
        }

        var loginEmail = TestEmails.Unique("codigo");
        using var codeResponse = await client.PostAsJsonAsync("/account/login-code", new { email = loginEmail }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, codeResponse.StatusCode);
        await sender.WaitForAsync(loginEmail);

        var adminId = await host.CreateAdminAsync();
        var invitedEmail = TestEmails.Unique("invitada");
        var userId = await CreateInvitedUserAsync(client, adminId, invitedEmail, "Laura");
        await sender.WaitForAsync(invitedEmail);
        await WaitUntilAsync(async () => (await host.RowsAsync()).Count == 0);

        Assert.Equal(0, sender.AttemptsFor(rolledBackTo));
        Assert.Equal(1, sender.CountFor(loginEmail));
        Assert.Equal(1, sender.CountFor(invitedEmail));
        Assert.Equal("Sent", await InvitationStatusAsync(client, adminId, userId));
    }

    [Fact]
    public async Task A_transient_smtp_failure_reschedules_without_duplicating_a_5xx_closes_for_good_and_a_body_cut_stays_uncertain()
    {
        var transientEmail = TestEmails.Unique("transitorio");
        var rejectedEmail = TestEmails.Unique("rechazado");
        var uncertainEmail = TestEmails.Unique("incierto");
        var attempts = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);

        await using var cutSmtp = new ScriptedSmtpServer(afterBody: null);
        var cutSmtpOptions = new SmtpOptions
        {
            Host = IPAddress.Loopback.ToString(),
            Port = cutSmtp.Port,
            Security = SecureSocketOptions.None,
            UserName = "user",
            Password = "password",
            FromAddress = "no-reply@example.test",
        };

        var sender = new CapturingEmailSender();
        await using var host = await HostAsync(sender, realTime: true, retryDelaySeconds: 1);
        sender.Respond = async (message, cancellationToken) =>
        {
            var attempt = attempts.AddOrUpdate(message.To, 1, (_, count) => count + 1);
            if (message.To == transientEmail)
            {
                return attempt == 1
                    ? EmailSendResult.Failed(EmailSendOutcome.TemporarilyRejected, 421)
                    : EmailSendResult.Sent($"<{message.Id:N}@tests.example>");
            }

            if (message.To == rejectedEmail)
            {
                return EmailSendResult.Failed(EmailSendOutcome.Rejected, 550);
            }

            if (message.To == uncertainEmail)
            {
                // Corte real de conexión TCP después de enviar el cuerpo SMTP: SmtpEmailSender lo clasifica Uncertain.
                await using var scope = host.Api.Services.CreateAsyncScope();
                var realSmtp = new SmtpEmailSender(
                    Options.Create(cutSmtpOptions),
                    scope.ServiceProvider.GetRequiredService<ISystemSettingsReader>(),
                    TimeSpan.FromSeconds(10));
                return await realSmtp.SendAsync(message, cancellationToken);
            }

            return EmailSendResult.Sent($"<{message.Id:N}@tests.example>");
        };

        using var client = host.Api.CreateClient();
        var adminId = await host.CreateAdminAsync();

        var transientUser = await CreateInvitedUserAsync(client, adminId, transientEmail, "Ana");
        var rejectedUser = await CreateInvitedUserAsync(client, adminId, rejectedEmail, "Beto");
        var uncertainUser = await CreateInvitedUserAsync(client, adminId, uncertainEmail, "Carla");

        await sender.WaitForAsync(transientEmail);
        await WaitUntilAsync(async () => (await host.RowsAsync()).Count == 0);

        Assert.Equal((2, 1), (sender.AttemptsFor(transientEmail), sender.CountFor(transientEmail)));
        Assert.Equal("Sent", await InvitationStatusAsync(client, adminId, transientUser));

        Assert.Equal((1, 0), (sender.AttemptsFor(rejectedEmail), sender.CountFor(rejectedEmail)));
        Assert.Equal("Failed", await InvitationStatusAsync(client, adminId, rejectedUser));

        Assert.True(cutSmtp.ReceivedBody);
        Assert.Equal((1, 0), (sender.AttemptsFor(uncertainEmail), sender.CountFor(uncertainEmail)));
        Assert.Equal("Uncertain", await InvitationStatusAsync(client, adminId, uncertainUser));
    }

    [Fact]
    public async Task A_login_code_whose_retry_falls_after_its_expiry_is_dropped_and_never_sent_late()
    {
        var codeEmail = TestEmails.Unique("vence");
        var sender = new CapturingEmailSender
        {
            Respond = (message, _) => Task.FromResult(message.To == codeEmail
                ? EmailSendResult.Failed(EmailSendOutcome.ConnectionFailed)
                : EmailSendResult.Sent($"<{message.Id:N}@tests.example>")),
        };

        // El código vence en la cola al segundo (ResendCooldownSeconds = 1) y el primer reintento caería a los 2 s: se descarta.
        await using var host = await HostAsync(sender, retryDelaySeconds: 2, resendCooldownSeconds: 1);
        using var client = host.Api.CreateClient();

        using var response = await client.PostAsJsonAsync("/account/login-code", new { email = codeEmail }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);

        await WaitUntilAsync(() => sender.AttemptsFor(codeEmail) == 1 && host.RowsCountSync() == 0);

        // Aunque el servidor vuelva y pase el tiempo, nunca sale tarde.
        sender.Respond = null;
        factory.Clock.Advance(TimeSpan.FromSeconds(10));
        await Task.Delay(300, Ct);

        Assert.Equal((1, 0), (sender.AttemptsFor(codeEmail), sender.CountFor(codeEmail)));
    }

    [Fact]
    public async Task When_the_host_stops_before_the_smtp_body_the_delivery_returns_to_pending_and_the_next_startup_sends_it_once()
    {
        using var silentServer = new TcpListener(IPAddress.Loopback, 0);
        silentServer.Start();
        var connected = silentServer.AcceptTcpClientAsync(Ct).AsTask();
        var to = TestEmails.Unique("apagado");
        var connection = factory.NewDatabaseConnectionString("email_stop");
        await ApiFactory.CreateSchemaAsync(connection, Ct);

        var smtp = new SmtpOptions
        {
            Host = IPAddress.Loopback.ToString(),
            Port = ((IPEndPoint)silentServer.LocalEndpoint).Port,
            Security = SecureSocketOptions.None,
            UserName = "user",
            Password = "password",
            FromAddress = "no-reply@example.test",
        };

        TcpClient? silent = null;
        var first = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("Email:ProcessInBackground", "true")
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddScoped<IEmailSender>(provider => new SmtpEmailSender(
                    Options.Create(smtp),
                    provider.GetRequiredService<ISystemSettingsReader>(),
                    TimeSpan.FromSeconds(30)));
            }));
        try
        {
            await first.Services.SeedDatabaseAsync(Ct);
            using var client = first.CreateClient();
            using var response = await client.PostAsJsonAsync("/account/login-code", new { email = to }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            silent = await connected.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        }
        finally
        {
            await first.DisposeAsync();
            silent?.Dispose();
        }

        // Antes de levantar el segundo host, la fila volvió a pendiente (ClaimedAtUtc == null).
        var optionsBuilder = new DbContextOptionsBuilder<ApplicationDbContext>();
        optionsBuilder.UseNpgsql(connection);
        optionsBuilder.UseOpenIddict<Guid>();
        await using (var checkDb = new ApplicationDbContext(optionsBuilder.Options))
        {
            var pending = Assert.Single(await checkDb.Set<QueuedDelivery>().AsNoTracking().ToListAsync(Ct));
            Assert.Equal(((DateTime?)null, (DateTime?)null), (pending.ClaimedAtUtc, pending.AvailableAtUtc));
        }

        var sender = new CapturingEmailSender();
        await using var second = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("Email:ProcessInBackground", "true")
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(sender);
            }));
        try
        {
            _ = second.Server;
            await sender.WaitForAsync(to);
            await WaitUntilAsync(async () =>
            {
                await using var scope = second.Services.CreateAsyncScope();
                return !await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                    .Set<QueuedDelivery>().AnyAsync(Ct);
            });

            Assert.Equal((1, 1), (sender.AttemptsFor(to), sender.CountFor(to)));
        }
        finally
        {
            await using var scope = second.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureDeletedAsync(Ct);
        }
    }

    private static async Task<Guid> CreateInvitedUserAsync(HttpClient client, Guid adminId, string email, string displayName)
    {
        using var response = await client.SendAsync(
            HttpMethod.Post,
            "/api/users",
            JsonContent.Create(new { email, displayName, invitation = new { channel = "Email" } }),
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
        CapturingEmailSender sender,
        bool realTime = false,
        int retryDelaySeconds = 2,
        int resendCooldownSeconds = 0)
    {
        var connection = factory.NewDatabaseConnectionString("email_wolverine");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("Email:ProcessInBackground", "true")
            .UseSetting("Email:RetryDelaySeconds", retryDelaySeconds.ToString(CultureInfo.InvariantCulture))
            .UseSetting("Authentication:LoginCode:ResendCooldownSeconds", resendCooldownSeconds.ToString(CultureInfo.InvariantCulture))
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(sender);
                if (realTime)
                {
                    services.RemoveAll<TimeProvider>();
                    services.AddSingleton(TimeProvider.System);
                }
            }));
        await api.Services.SeedDatabaseAsync();
        return new IsolatedHost(api);
    }

    private static Task WaitUntilAsync(Func<bool> condition) => WaitUntilAsync(() => Task.FromResult(condition()));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        while (!await condition())
        {
            await Task.Delay(30, timeout.Token);
        }
    }

    private sealed class IsolatedHost(WebApplicationFactory<Program> api) : IAsyncDisposable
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

        public async Task<List<QueuedDelivery>> RowsAsync()
        {
            await using var scope = api.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .Set<QueuedDelivery>().AsNoTracking().Where(row => row.Channel == "email").ToListAsync(Ct);
        }

        public int RowsCountSync()
        {
            using var scope = api.Services.CreateScope();
            return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .Set<QueuedDelivery>().AsNoTracking().Count(row => row.Channel == "email");
        }

        public async ValueTask DisposeAsync()
        {
            await using (var scope = api.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureDeletedAsync();
            }

            await api.DisposeAsync();
        }
    }
}
