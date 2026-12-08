using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Emails;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Delivery;
using ArquitecturaBase.Domain.Results;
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
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Emails;

/// <summary>
/// N5, N8 y MW3 sobre la cola durable con Wolverine: apagar un host mientras un correo espera su reintento o mientras se conecta a un
/// servidor que no responde no pierde nada y la copia siguiente lo manda una sola vez; una invitación que no puede salir antes de vencer
/// queda fallida; y una cuya fila venció sin noticias queda incierta.
/// </summary>
public sealed class EmailQueueShutdownTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_email_waiting_for_its_retry_survives_the_shutdown_and_another_copy_sends_it_once()
    {
        var connection = factory.NewDatabaseConnectionString("email_retry_shutdown");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var to = TestEmails.Unique("espera");
        var sender = new CapturingEmailSender
        {
            Respond = (message, _) => Task.FromResult(message.To == to
                ? EmailSendResult.Failed(EmailSendOutcome.ConnectionFailed)
                : EmailSendResult.Sent($"<{message.Id:N}@tests.example>")),
        };

        try
        {
            await using (var first = Host(connection, sender, retryDelaySeconds: 60))
            {
                await first.Services.SeedDatabaseAsync(Ct);
                await EnqueueAsync(first, new EmailMessage(to, "Asunto", "<p>Hola</p>", "Hola"));
                await WaitUntilAsync(() => sender.AttemptsFor(to) == 1);
                await WaitUntilAsync(async () => (await RowsAsync(connection)).Any(row => row.ClaimedAtUtc == null && row.AvailableAtUtc != null));
            }

            var waiting = Assert.Single(await RowsAsync(connection));
            Assert.Null(waiting.ClaimedAtUtc);

            sender.Respond = null;
            factory.Clock.Advance(TimeSpan.FromMinutes(2));

            await using var second = Host(connection, sender);
            _ = second.Server;

            await sender.WaitForAsync(to);
            await WaitUntilAsync(async () => (await RowsAsync(connection)).Count == 0);
            Assert.Equal((2, 1), (sender.AttemptsFor(to), sender.CountFor(to)));
        }
        finally
        {
            await DropDatabaseAsync(connection);
        }
    }

    [Fact]
    public async Task An_email_cut_by_the_shutdown_while_it_connects_to_a_silent_server_goes_back_to_the_queue()
    {
        using var silentServer = new TcpListener(IPAddress.Loopback, 0);
        silentServer.Start();
        var connected = silentServer.AcceptTcpClientAsync(Ct).AsTask();
        var to = TestEmails.Unique("smtp-caido");
        var connection = factory.NewDatabaseConnectionString("email_cut_shutdown");
        await ApiFactory.CreateSchemaAsync(connection, Ct);

        try
        {
            var smtp = new SmtpOptions
            {
                Host = IPAddress.Loopback.ToString(),
                Port = ((IPEndPoint)silentServer.LocalEndpoint).Port,
                Security = SecureSocketOptions.None,
                UserName = "user",
                Password = "password",
                FromAddress = "no-reply@example.test",
            };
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
            TcpClient? silent = null;
            try
            {
                await first.Services.SeedDatabaseAsync(Ct);
                await EnqueueAsync(first, new EmailMessage(to, "Asunto", "<p>Hola</p>", "Hola"));
                silent = await connected.WaitAsync(TimeSpan.FromSeconds(15), Ct);
                Assert.NotNull(Assert.Single(await RowsAsync(connection)).ClaimedAtUtc);
            }
            finally
            {
                // La copia se apaga mientras espera el saludo SMTP; la conexión sigue abierta y muda hasta entonces.
                await first.DisposeAsync();
                silent?.Dispose();
            }

            var givenBack = Assert.Single(await RowsAsync(connection));
            Assert.Equal(((DateTime?)null, (DateTime?)null), (givenBack.ClaimedAtUtc, givenBack.AvailableAtUtc));

            var sender = new CapturingEmailSender();
            await using var second = Host(connection, sender);
            _ = second.Server;

            await sender.WaitForAsync(to);
            await WaitUntilAsync(async () => (await RowsAsync(connection)).Count == 0);
            Assert.Equal(1, sender.CountFor(to));
        }
        finally
        {
            await DropDatabaseAsync(connection);
        }
    }

    [Fact]
    public async Task An_invitation_that_cannot_go_out_before_it_expires_is_failed()
    {
        using var client = factory.CreateClient();
        var admin = await AdminUsersApi.SignInAsync(factory, client);
        var email = TestEmails.Unique("vence");
        factory.EmailSender.Respond = (message, _) => Task.FromResult(message.To == email
            ? EmailSendResult.Failed(EmailSendOutcome.AuthenticationFailed)
            : EmailSendResult.Sent($"<{message.Id:N}@tests.example>"));
        try
        {
            var userId = await admin.CreateOkAsync(new { email, displayName = "Laura", invitation = new { channel = "Email" } });
            await WaitUntilAsync(() => factory.EmailSender.AttemptsFor(email) == 1);
            await WaitUntilAsync(async () => (await FactoryRowsAsync()).Any(row => row.ClaimedAtUtc == null && row.AvailableAtUtc != null));
            Assert.Equal("Pending", (await admin.DetailAsync(userId)).GetProperty("lastInvitation").GetProperty("deliveryStatus").GetString());

            // Un minuto antes de que venza su día, el intento siguiente falla también y el próximo caería después de vencer.
            factory.Clock.Advance(TimeSpan.FromDays(1) - TimeSpan.FromMinutes(1));
            await WaitUntilAsync(async () => (await FactoryRowsAsync()).Count == 0);

            Assert.Equal(2, factory.EmailSender.AttemptsFor(email));
            admin = await AdminUsersApi.SignInAsync(factory, client);
            var last = (await admin.DetailAsync(userId)).GetProperty("lastInvitation");
            Assert.Equal(("Email", "Failed"), (last.GetProperty("channel").GetString(), last.GetProperty("deliveryStatus").GetString()));
        }
        finally
        {
            factory.EmailSender.Respond = null;
        }
    }

    // An invitation whose row expired without any attempt (no copy ran during its day, or one abandoned its claim mid-send) is not
    // pending forever: once the queue cannot hold it any more, it may or may not have gone out.
    [Fact]
    public async Task An_invitation_whose_row_expired_without_news_is_uncertain()
    {
        var connection = factory.NewDatabaseConnectionString("email_expired_row");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var sender = new CapturingEmailSender();
        var email = TestEmails.Unique("sin-copia");

        try
        {
            await using var offline = Host(connection, sender, processInBackground: false);
            await offline.Services.SeedDatabaseAsync(Ct);
            using var client = offline.CreateClient();
            var adminId = await CreateAdminAsync(offline);
            var adminUserId = adminId.ToString("D", CultureInfo.InvariantCulture);

            using var create = await client.SendAsync(
                HttpMethod.Post,
                "/api/users",
                JsonContent.Create(new { email, displayName = "Laura", invitation = new { channel = "Email" } }),
                userId: adminUserId);
            Assert.Equal(HttpStatusCode.Created, create.StatusCode);
            var userId = (await create.ReadJsonAsync()).GetProperty("id").GetGuid();

            using var before = await client.SendAsync(HttpMethod.Get, $"/api/users/{userId}", userId: adminUserId);
            Assert.Equal("Pending", (await before.ReadJsonAsync()).GetProperty("lastInvitation").GetProperty("deliveryStatus").GetString());

            factory.Clock.Advance(QueuedDelivery.DefaultLifetime + TimeSpan.FromMinutes(1));

            await using (var scope = offline.Services.CreateAsyncScope())
            {
                var deliveries = scope.ServiceProvider.GetRequiredService<IDeliveryQueueService>();
                var claimed = await deliveries.ClaimNextAsync("email", [nameof(EmailMessage)], Ct);
                Assert.True(claimed.IsSuccess);
                Assert.Null(claimed.Value);
                Assert.True((await deliveries.PurgeExpiredAsync(Ct)).IsSuccess);
            }

            Assert.Empty(await RowsAsync(connection));
            Assert.Equal(0, sender.AttemptsFor(email));
            using var after = await client.SendAsync(HttpMethod.Get, $"/api/users/{userId}", userId: adminUserId);
            Assert.Equal("Uncertain", (await after.ReadJsonAsync()).GetProperty("lastInvitation").GetProperty("deliveryStatus").GetString());
        }
        finally
        {
            await DropDatabaseAsync(connection);
        }
    }

    // N8: the host stops its workers at once and together, and the worst send plus what settles it fits in its shutdown.
    [Fact]
    public void The_longest_send_and_what_settles_it_fit_in_the_shutdown()
    {
        var host = factory.Services.GetRequiredService<IOptions<HostOptions>>().Value;

        Assert.True(host.ServicesStopConcurrently);
        Assert.True(SmtpEmailSender.DefaultDeadline + EmailDeliveryProcessor.SettleTimeout + TimeSpan.FromSeconds(3) <= host.ShutdownTimeout);
    }

    private WebApplicationFactory<Program> Host(
        string connection,
        CapturingEmailSender sender,
        int retryDelaySeconds = 2,
        bool processInBackground = true) =>
        factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("Email:ProcessInBackground", processInBackground ? "true" : "false")
            .UseSetting("Email:RetryDelaySeconds", retryDelaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(sender);
            }));

    private static async Task<Guid> CreateAdminAsync(WebApplicationFactory<Program> api)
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

    private static async Task EnqueueAsync(WebApplicationFactory<Program> api, EmailMessage message)
    {
        await using var scope = api.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
        {
            Assert.True(await scope.ServiceProvider.GetRequiredService<IEmailQueue>().TryEnqueueAsync(message, token));
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);
    }

    private Task<List<QueuedDelivery>> FactoryRowsAsync() =>
        factory.ExecuteDbContextAsync(db => db.Set<QueuedDelivery>().AsNoTracking().Where(row => row.Channel == "email").ToListAsync(Ct));

    private static async Task<List<QueuedDelivery>> RowsAsync(string connection)
    {
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>();
        builder.UseNpgsql(connection);
        builder.UseOpenIddict<Guid>();
        await using var db = new ApplicationDbContext(builder.Options);
        return await db.Set<QueuedDelivery>().AsNoTracking().Where(row => row.Channel == "email").ToListAsync(Ct);
    }

    private static async Task DropDatabaseAsync(string connection)
    {
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>();
        builder.UseNpgsql(connection);
        builder.UseOpenIddict<Guid>();
        await using var db = new ApplicationDbContext(builder.Options);
        await db.Database.EnsureDeletedAsync(Ct);
    }

    private static Task WaitUntilAsync(Func<bool> condition) => WaitUntilAsync(() => Task.FromResult(condition()));

    private static async Task WaitUntilAsync(Func<Task<bool>> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));

        while (!await condition())
        {
            await Task.Delay(50, timeout.Token);
        }
    }
}
