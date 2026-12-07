using System.Globalization;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// La pasada diaria de retención (<see cref="HelpdeskClosedRequestRetentionBackgroundService"/>) sobre PostgreSQL: borra los
/// pedidos cerrados cuyo <c>ClosedAtUtc</c> venció según <c>ClosedRequestRetentionDays</c>, junto con sus hijos y filas
/// <c>StoredFile</c>, sin llamar a Jira, y deja intactos los cerrados sin vencer, los reabiertos, los problemas resueltos que
/// todavía esperan «¿Se arregló?» y los que tienen una respuesta que todavía no llegó a Jira.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskClosedRequestRetentionTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly List<Guid> seededRequests = [];
    private readonly List<Guid> seededFiles = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await ResetSettingsAsync();

    public async ValueTask DisposeAsync()
    {
        if (seededRequests.Count > 0 || seededFiles.Count > 0)
        {
            await factory.InTransactionAsync(async services =>
            {
                var db = services.GetRequiredService<ApplicationDbContext>();
                db.RemoveRange(await db.Set<HelpdeskRequest>().Where(row => seededRequests.Contains(row.Id)).ToListAsync(Ct));
                db.RemoveRange(await db.Set<StoredFile>().Where(row => seededFiles.Contains(row.Id)).ToListAsync(Ct));
            });
        }

        await ResetSettingsAsync();
    }

    [Fact]
    public async Task A_daily_sweep_deletes_expired_closed_requests_and_their_files_without_calling_jira_skipping_unexpired_reopened_awaiting_confirmation_and_unsent()
    {
        var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);
        await using var host = factory.WithWebHostBuilder(builder => builder
            .ConfigureTestServices(services => HelpdeskTestModule.UseJira(services, jira)));

        // Configure 3-day retention and a 5-day confirmation window, so we exercise both cutoffs from the settings.
        await factory.InTransactionAsync(async services =>
        {
            var repo = services.GetRequiredService<IHelpdeskSettingsRepository>();
            var settings = await repo.GetAsync(Ct);
            if (settings is null)
            {
                settings = HelpdeskSettings.Create();
                repo.Add(settings);
            }

            Assert.True(settings.Update(settings.Revision, 100, 5, 3, 5).IsSuccess);
        });

        var baseTime = factory.Clock.GetUtcNow().UtcDateTime;
        // Replies created now are before T0 = baseTime + 1h, except answeredProblem whose reply is saved after T0.
        var closedAt = baseTime.AddHours(1);
        var expiredProblem = await SeedAsync(HelpdeskRequestType.Problem, HelpdeskTicketStatus.Done, closedAt.AddDays(-6));
        var expiredDeleted = await SeedAsync(HelpdeskRequestType.Problem, HelpdeskTicketStatus.Deleted, closedAt, sentInitialReply: false);
        var expiredImprovement = await SeedAsync(HelpdeskRequestType.Improvement, HelpdeskTicketStatus.Done, closedAt);
        var awaitingConfirmation = await SeedAsync(HelpdeskRequestType.Problem, HelpdeskTicketStatus.Done, closedAt);
        var answeredProblem = await SeedAsync(HelpdeskRequestType.Problem, HelpdeskTicketStatus.Done, closedAt, addInitialReply: false);
        var repliedProblem = await SeedAsync(HelpdeskRequestType.Problem, HelpdeskTicketStatus.Done, closedAt, addInitialReply: false);
        var unexpired = await SeedAsync(HelpdeskRequestType.Improvement, HelpdeskTicketStatus.Done, closedAt.AddDays(2));
        var reopened = await SeedAsync(HelpdeskRequestType.Problem, HelpdeskTicketStatus.Done, closedAt.AddDays(-20), reopen: true);
        // Its reply has not reached Jira yet (sending or «No se pudo enviar»): deleting it would lose it.
        var unsent = await SeedAsync(HelpdeskRequestType.Improvement, HelpdeskTicketStatus.Done, closedAt.AddDays(-20), sentInitialReply: false);

        // After closedAt, answeredProblem answers «¿Se arregló?» and repliedProblem only replies, which does not end the wait.
        factory.Clock.Advance(TimeSpan.FromHours(2));
        await ConfirmAsync(answeredProblem.RequestId);
        await AddReplyAsync(repliedProblem.RequestId);

        // Advance 4 days from closedAt (already +1h past closedAt, so +3d23h = +4d from closedAt).
        factory.Clock.Advance(TimeSpan.FromDays(4));

        var callsBefore = jira.CallsReceived;
        var worker = host.Services.GetRequiredService<HelpdeskClosedRequestRetentionBackgroundService>();
        await worker.RunAsync(Ct);

        Assert.Equal(callsBefore, jira.CallsReceived);
        await factory.ExecuteDbContextAsync(async db =>
        {
            foreach (var removed in new[] { expiredProblem, expiredDeleted, expiredImprovement, answeredProblem })
            {
                Assert.False(await db.Set<HelpdeskRequest>().AnyAsync(row => row.Id == removed.RequestId, Ct));
                Assert.False(await db.Set<HelpdeskRequestAttachment>().AnyAsync(row => row.RequestId == removed.RequestId, Ct));
                Assert.False(await db.Set<HelpdeskSupportComment>().AnyAsync(row => row.RequestId == removed.RequestId, Ct));
                Assert.False(await db.Set<HelpdeskReply>().AnyAsync(row => row.RequestId == removed.RequestId, Ct));
                Assert.False(await db.Set<StoredFile>().AnyAsync(row => removed.FileIds.Contains(row.Id), Ct));
            }

            foreach (var kept in new[] { awaitingConfirmation, repliedProblem, unexpired, reopened, unsent })
            {
                Assert.True(await db.Set<HelpdeskRequest>().AnyAsync(row => row.Id == kept.RequestId, Ct));
                Assert.Equal(2, await db.Set<StoredFile>().CountAsync(row => kept.FileIds.Contains(row.Id), Ct));
            }
        });

        // Advance 1 more day: the 5-day confirmation window of the settings has now elapsed too; reopened still stays.
        factory.Clock.Advance(TimeSpan.FromDays(1));
        await worker.RunAsync(Ct);

        await factory.ExecuteDbContextAsync(async db =>
        {
            Assert.False(await db.Set<HelpdeskRequest>().AnyAsync(row => row.Id == awaitingConfirmation.RequestId, Ct));
            Assert.False(await db.Set<HelpdeskRequest>().AnyAsync(row => row.Id == repliedProblem.RequestId, Ct));
            Assert.False(await db.Set<HelpdeskRequest>().AnyAsync(row => row.Id == unexpired.RequestId, Ct));
            Assert.True(await db.Set<HelpdeskRequest>().AnyAsync(row => row.Id == reopened.RequestId, Ct));
            Assert.True(await db.Set<HelpdeskRequest>().AnyAsync(row => row.Id == unsent.RequestId, Ct));
        });
    }

    private async Task<(Guid RequestId, Guid[] FileIds)> SeedAsync(HelpdeskRequestType type, HelpdeskTicketStatus status,
        DateTime closedAtUtc, bool addInitialReply = true, bool reopen = false, bool sentInitialReply = true)
    {
        var requesterId = Guid.CreateVersion7();
        var key = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        var capture = StoredFile.Create(requesterId, "captura.png", "image/png", 120, new string('a', 64), $"helpdesk/ret/{Guid.NewGuid():N}.png", null);
        var video = StoredFile.Create(requesterId, "video.mp4", "video/mp4", 4096, new string('b', 64), HelpdeskRequest.VideoKeyFor(requesterId, Guid.CreateVersion7()), null);
        var request = HelpdeskRequest.Create(type, "Pedido " + key, "Detalle.", requesterId,
            "Ana Pruebas", "ana@example.com", "Pedidos", "/orders", null, "abc1234", [capture.Id], closedAtUtc.AddHours(-3), video.Id).Value;
        Assert.True(request.RecordTicket(key).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        HelpdeskReply? reply = null;
        if (addInitialReply)
        {
            reply = HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, "Comentario previo", factory.Clock.GetUtcNow().UtcDateTime).Value;
            if (sentInitialReply) Assert.True(reply.MarkSent(CommentId()).IsSuccess);
        }

        if (status == HelpdeskTicketStatus.Deleted)
        {
            request.SyncTicket(HelpdeskTicketStatus.InProgress, [new HelpdeskSupportCommentContent("10001", "Lo vimos.", closedAtUtc.AddHours(-1))], closedAtUtc.AddHours(-1));
            request.MarkDeletedInJira(closedAtUtc);
        }
        else
        {
            request.SyncTicket(status, [new HelpdeskSupportCommentContent("10001", "Listo.", closedAtUtc)], closedAtUtc, closedAtUtc);
            if (reopen) request.SyncTicket(HelpdeskTicketStatus.InProgress, [], closedAtUtc.AddHours(2), closedAtUtc.AddHours(2));
        }

        await factory.InTransactionAsync(services =>
        {
            var files = services.GetRequiredService<IStoredFileRepository>();
            files.Add(capture);
            files.Add(video);
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            if (reply is not null) services.GetRequiredService<IHelpdeskReplyRepository>().Add(reply);

            return Task.CompletedTask;
        });

        seededRequests.Add(request.Id);
        seededFiles.AddRange([capture.Id, video.Id]);
        return (request.Id, [capture.Id, video.Id]);
    }

    private Task AddReplyAsync(Guid requestId) => factory.InTransactionAsync(async services =>
    {
        var request = Assert.IsType<HelpdeskRequest>(await services.GetRequiredService<IHelpdeskRequestRepository>().GetAsync(requestId, Ct));
        var reply = HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, "Gracias", factory.Clock.GetUtcNow().UtcDateTime).Value;
        Assert.True(reply.MarkSent(CommentId()).IsSuccess);
        services.GetRequiredService<IHelpdeskReplyRepository>().Add(reply);
    });

    private Task ConfirmAsync(Guid requestId) => factory.InTransactionAsync(async services =>
    {
        var request = Assert.IsType<HelpdeskRequest>(await services.GetRequiredService<IHelpdeskRequestRepository>().GetAsync(requestId, Ct));
        var reply = request.Confirm(request.RequesterUserId!.Value, true, null, 5, factory.Clock.GetUtcNow().UtcDateTime).Value;
        Assert.True(reply.MarkSent(CommentId()).IsSuccess);
        services.GetRequiredService<IHelpdeskReplyRepository>().Add(reply);
    });

    // The id of the comment of a reply that reached Jira.
    private static string CommentId() => Random.Shared.Next(10_000, 99_999).ToString(CultureInfo.InvariantCulture);

    private async Task ResetSettingsAsync() => await factory.ExecuteDbContextAsync(db =>
        db.Database.ExecuteSqlRawAsync($"DELETE FROM \"HelpdeskSettings\" WHERE \"Id\" = '{HelpdeskSettings.SingletonIdValue}'", Ct));
}
