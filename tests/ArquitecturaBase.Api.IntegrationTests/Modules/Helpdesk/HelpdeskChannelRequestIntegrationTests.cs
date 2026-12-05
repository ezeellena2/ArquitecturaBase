using System.Net;
using System.Security.Cryptography;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskChannelRequestIntegrationTests(ApiFactory factory)
{
    private const string Requests = "/api/helpdesk/requests";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 4, 5, 6];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_channel_request_reaches_jira_with_whatsapp_header_and_copied_captures_exposes_origin_in_detail_and_deduplicates_proposal()
    {
        var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);
        var files = new MemoryBrandFiles();
        await using var host = Host(jira, files, background: true);
        var (person, email, userId) = await AccountWithIdAsync(host, "Ana Canal");
        using var client = person;

        var pngDescriptor = await StageCaptureAsync(files, "whatsapp/inbound/" + Guid.NewGuid().ToString("N"), Png, "image/png");
        var jpgDescriptor = await StageCaptureAsync(files, "whatsapp/inbound/" + Guid.NewGuid().ToString("N"), Jpeg, "image/jpeg");
        var proposalId = Guid.CreateVersion7();
        var title = "Pedido WhatsApp " + Guid.NewGuid().ToString("N");
        Guid? createdId = null;

        try
        {
            var created = await ExecuteChannelAsync(host, channel => channel.CreateAsync(new SupportRequestCreationRequest(
                userId,
                SupportRequestKind.Problem,
                title,
                "Al guardar desde el teléfono sale un cartel de error.",
                "whatsapp",
                [pngDescriptor, jpgDescriptor],
                proposalId), Ct));

            // The channel answers without waiting for the ticket (AB-256); the worker in the background sends it right after.
            Assert.True(created.IsSuccess);
            createdId = created.Value.RequestId;
            Assert.Null(created.Value.TicketKey);

            var ticket = await TicketAsync(jira, created.Value.RequestId, attachments: 2);
            Assert.Equal(title, ticket.Summary);
            Assert.Contains($"Pidió: Ana Canal ({email})", ticket.Description, StringComparison.Ordinal);
            Assert.Contains("Pidió por WhatsApp", ticket.Description, StringComparison.Ordinal);
            Assert.DoesNotContain("Pantalla:", ticket.Description, StringComparison.Ordinal);
            Assert.Equal([Png, Jpeg], ticket.Attachments.Select(attachment => attachment.Content));

            // Repeated proposal returns AlreadyCreated with the same request id and ticket key without creating another ticket.
            var repeated = await ExecuteChannelAsync(host, channel => channel.CreateAsync(new SupportRequestCreationRequest(
                userId,
                SupportRequestKind.Problem,
                title,
                "Al guardar desde el teléfono sale un cartel de error.",
                "whatsapp",
                [pngDescriptor, jpgDescriptor],
                proposalId), Ct));

            Assert.True(repeated.IsFailure);
            Assert.True(SupportRequestChannelErrors.TryGetAlreadyCreated(repeated.Error, out var existingId, out var existingKey));
            Assert.Equal((created.Value.RequestId, ticket.Key), (existingId, existingKey));
            Assert.Equal(1, jira.CreateCalls);

            // Detail endpoint includes origin: "whatsapp" on channel requests and omits it on app requests.
            using var channelDetailResponse = await client.GetAsync($"{Requests}/{created.Value.RequestId}", Ct);
            Assert.Equal(HttpStatusCode.OK, channelDetailResponse.StatusCode);
            var channelDetail = await channelDetailResponse.ReadJsonAsync();
            Assert.Equal("whatsapp", channelDetail.GetProperty("origin").GetString());
            Assert.Equal(2, channelDetail.GetProperty("captures").GetArrayLength());

            var appRequestId = await SeedAppRequestAsync(userId);
            try
            {
                using var appDetailResponse = await client.GetAsync($"{Requests}/{appRequestId}", Ct);
                Assert.Equal(HttpStatusCode.OK, appDetailResponse.StatusCode);
                var appDetail = await appDetailResponse.ReadJsonAsync();
                Assert.False(appDetail.TryGetProperty("origin", out _));
            }
            finally
            {
                await RemoveAsync(appRequestId);
            }
        }
        finally
        {
            if (createdId is { } id) await RemoveAsync(id);
        }
    }

    [Fact]
    public async Task Hourly_limit_in_database_counts_app_and_channel_requests_together()
    {
        var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);
        var files = new MemoryBrandFiles();
        await using var host = Host(jira, files, background: false, requestsPerHour: 3);
        var (person, _, userId) = await AccountWithIdAsync(host, "Tope Horario");
        using var client = person;
        var ids = new List<Guid>();

        try
        {
            // 2 requests from the app + 1 from the channel = 3 in the hour.
            ids.Add(await SeedAppRequestAsync(userId));
            ids.Add(await SeedAppRequestAsync(userId));

            var third = await ExecuteChannelAsync(host, channel => channel.CreateAsync(new SupportRequestCreationRequest(
                userId, SupportRequestKind.Improvement, "Tercero por canal", "Descripción válida", "whatsapp", [], Guid.CreateVersion7()), Ct));
            Assert.True(third.IsSuccess);
            ids.Add(third.Value.RequestId);

            var fourth = await ExecuteChannelAsync(host, channel => channel.CreateAsync(new SupportRequestCreationRequest(
                userId, SupportRequestKind.Problem, "Cuarto bloqueado", "Descripción válida", "whatsapp", [], Guid.CreateVersion7()), Ct));

            Assert.True(fourth.IsFailure);
            Assert.True(SupportRequestChannelErrors.TryGetRateLimit(fourth.Error, out var limit, out var retryAfter));
            Assert.Equal(3, limit);
            Assert.True(retryAfter > 0 && retryAfter <= 3600);
        }
        finally
        {
            foreach (var id in ids) await RemoveAsync(id);
        }
    }

    private WebApplicationFactory<Program> Host(SimulatedJira jira, MemoryBrandFiles files, bool background, int? requestsPerHour = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Helpdesk:Worker:ProcessInBackground", background ? "true" : "false");
            if (requestsPerHour is { } perHour) builder.UseSetting("Helpdesk:RequestsPerHour", perHour.ToString(System.Globalization.CultureInfo.InvariantCulture));
            builder.ConfigureTestServices(services =>
            {
                HelpdeskTestModule.UseJira(services, jira);
                services.RemoveAll<IPrivateFileStore>();
                services.AddSingleton<IPrivateFileStore>(files);
            });
        });

    // The worker in the background classifies (without the assistant: unclassified) and creates the ticket, captures included, while
    // this clock moves 100 ms each 50 ms of real time, for up to 30 s of real time.
    private async Task<SimulatedJiraIssue> TicketAsync(SimulatedJira jira, Guid requestId, int attachments)
    {
        for (var round = 0; round < 600; round++)
        {
            if (jira.IssuesLabeled($"pedido-{requestId:D}") is [var issue] && issue.Attachments.Count == attachments) return issue;
            factory.Clock.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(50, Ct);
        }

        return Assert.Single(jira.IssuesLabeled($"pedido-{requestId:D}"));
    }

    private static async Task<T> ExecuteChannelAsync<T>(WebApplicationFactory<Program> host, Func<ISupportRequestChannel, Task<T>> action)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<ISupportRequestChannel>());
    }

    private static async Task<SupportRequestCaptureDescriptor> StageCaptureAsync(MemoryBrandFiles files, string key, byte[] content, string contentType)
    {
        await using var stream = new MemoryStream(content, writable: false);
        await files.WriteOnceAsync(key, stream, contentType, Ct);
        return new SupportRequestCaptureDescriptor(key, contentType, content.LongLength, Convert.ToHexStringLower(SHA256.HashData(content)));
    }

    private async Task<Guid> SeedAppRequestAsync(Guid userId) => await factory.InTransactionAsync(services =>
    {
        var request = HelpdeskRequest.Create(
            HelpdeskRequestType.Problem,
            "Pedido desde la app",
            "Creado desde la pantalla de soporte.",
            userId,
            "Ana Canal",
            "ana@example.com",
            "Formularios",
            "/forms",
            lastTraceId: null,
            "1.0.0",
            [],
            factory.Clock.GetUtcNow().UtcDateTime).Value;
        services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
        return Task.FromResult(request.Id);
    });

    private async Task<(HttpClient Client, string Email, Guid UserId)> AccountWithIdAsync(WebApplicationFactory<Program> api, string displayName)
    {
        var email = TestEmails.Unique("helpdesk-channel");
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, [HelpdeskPermissions.Request], Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(email).Value, null, false, displayName, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, email, id);
    }

    private Task RemoveAsync(Guid requestId) => factory.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        if (await db.Set<HelpdeskRequest>().Include(x => x.Attachments).SingleOrDefaultAsync(x => x.Id == requestId, Ct) is not { } request) return;
        var ids = request.Attachments.Select(x => x.StoredFileId)
            .Concat(request.VideoFileId is { } videoId ? [videoId] : [])
            .ToArray();
        db.Remove(request);
        await db.SaveChangesAsync(Ct);
        db.RemoveRange(await db.Set<StoredFile>().Where(file => ids.Contains(file.Id)).ToListAsync(Ct));
    });
}
