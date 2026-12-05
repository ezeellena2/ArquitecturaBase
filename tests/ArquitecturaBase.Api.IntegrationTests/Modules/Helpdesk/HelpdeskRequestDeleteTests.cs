using System.Globalization;
using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// <c>DELETE api/helpdesk/requests/{id}</c> sobre PostgreSQL: 401, 403, 404 apagado, inexistente o de otra persona sin
/// <c>helpdesk.delete</c> (también con <c>helpdesk.readall</c>), 409 cuando no está cerrado y 204 cuando está «Resuelto» o
/// «Eliminado en Jira», borrando en una transacción la fila, sus respuestas, sus comentarios, sus adjuntos y sus
/// <c>StoredFile</c> (capturas y video) mientras el ticket sigue en Jira.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskRequestDeleteTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Requests = "/api/helpdesk/requests";
    private readonly List<Guid> seededRequests = [];
    private readonly List<Guid> seededFiles = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (seededRequests.Count == 0 && seededFiles.Count == 0) return;
        await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            db.RemoveRange(await db.Set<HelpdeskRequest>().Where(row => seededRequests.Contains(row.Id)).ToListAsync(Ct));
            db.RemoveRange(await db.Set<StoredFile>().Where(row => seededFiles.Contains(row.Id)).ToListAsync(Ct));
        });
    }

    [Fact]
    public async Task Delete_answers_401_without_session_403_without_permission_404_when_off_or_missing_or_foreign_and_409_when_not_closed()
    {
        using var anonymous = factory.CreateClient();
        var (outsider, _) = await AccountAsync(factory, []);
        var (owner, ownerId) = await AccountAsync(factory, [HelpdeskPermissions.Request]);
        var (readerOnly, _) = await AccountAsync(factory, [HelpdeskPermissions.ReadAll]);
        await using var off = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));
        var (offPerson, _) = await AccountAsync(off, [HelpdeskPermissions.Request]);

        var open = await SeedAsync(ownerId, HelpdeskTicketStatus.InProgress);
        var closed = await SeedAsync(ownerId, HelpdeskTicketStatus.Done);

        using var withoutSession = await anonymous.DeleteAsync($"{Requests}/{closed.RequestId}", Ct);
        using var withoutPermission = await outsider.DeleteAsync($"{Requests}/{closed.RequestId}", Ct);
        using var moduleOff = await offPerson.DeleteAsync($"{Requests}/{closed.RequestId}", Ct);
        using var missing = await owner.DeleteAsync($"{Requests}/{Guid.CreateVersion7()}", Ct);
        using var foreignOpen = await readerOnly.DeleteAsync($"{Requests}/{open.RequestId}", Ct);
        using var foreignClosed = await readerOnly.DeleteAsync($"{Requests}/{closed.RequestId}", Ct);
        using var ownOpen = await owner.DeleteAsync($"{Requests}/{open.RequestId}", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, withoutSession.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, withoutPermission.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, moduleOff.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignOpen.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignClosed.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, ownOpen.StatusCode);
        Assert.Equal("Helpdesk.Request.NotClosed", (await ownOpen.ReadJsonAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Owner_deletes_resolved_and_company_deleter_deletes_deleted_in_jira_removing_children_and_stored_files_while_jira_keeps_the_ticket()
    {
        var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => HelpdeskTestModule.UseJira(services, jira)));
        var (owner, ownerId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        // Only helpdesk.delete is granted directly: it includes helpdesk.readall and helpdesk.request.
        var (deleter, _) = await AccountAsync(host, [HelpdeskPermissions.Delete]);

        var resolved = await SeedAsync(ownerId, HelpdeskTicketStatus.Done, jira);
        var deletedInJira = await SeedAsync(ownerId, HelpdeskTicketStatus.Deleted, jira);

        using var ownerDelete = await owner.DeleteAsync($"{Requests}/{resolved.RequestId}", Ct);
        using var companyDelete = await deleter.DeleteAsync($"{Requests}/{deletedInJira.RequestId}", Ct);

        Assert.Equal(HttpStatusCode.NoContent, ownerDelete.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, companyDelete.StatusCode);

        await factory.ExecuteDbContextAsync(async db =>
        {
            foreach (var item in new[] { resolved, deletedInJira })
            {
                Assert.False(await db.Set<HelpdeskRequest>().AnyAsync(row => row.Id == item.RequestId, Ct));
                Assert.False(await db.Set<HelpdeskRequestAttachment>().AnyAsync(row => row.RequestId == item.RequestId, Ct));
                Assert.False(await db.Set<HelpdeskSupportComment>().AnyAsync(row => row.RequestId == item.RequestId, Ct));
                Assert.False(await db.Set<HelpdeskReply>().AnyAsync(row => row.RequestId == item.RequestId, Ct));
                Assert.False(await db.Set<StoredFile>().AnyAsync(row => item.FileIds.Contains(row.Id), Ct));
            }
        });

        Assert.Contains(jira.Issues, issue => issue.Key == resolved.TicketKey);
    }

    [Fact]
    public async Task The_openapi_document_declares_delete_with_204_404_and_409()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);

        var responses = document.GetProperty("paths").GetProperty($"{Requests}/{{id}}").GetProperty("delete").GetProperty("responses");
        Assert.True(responses.TryGetProperty("204", out _));
        Assert.True(responses.TryGetProperty("404", out _));
        Assert.True(responses.TryGetProperty("409", out _));
    }

    private async Task<(Guid RequestId, string TicketKey, Guid[] FileIds)> SeedAsync(Guid requesterId, HelpdeskTicketStatus status, SimulatedJira? jira = null)
    {
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var key = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999).ToString(CultureInfo.InvariantCulture);
        jira?.AddIssue(key, "cliente-pruebas");

        var capture = StoredFile.Create(requesterId, "captura.png", "image/png", 120, new string('a', 64), $"helpdesk/test/{Guid.NewGuid():N}.png", null);
        var video = StoredFile.Create(requesterId, "video.mp4", "video/mp4", 4096, new string('b', 64), HelpdeskRequest.VideoKeyFor(requesterId, Guid.CreateVersion7()), null);
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "Pedido " + key, "Detalle.", requesterId,
            "Ana Pruebas", "ana@example.com", "Pedidos", "/orders", null, "abc1234", [capture.Id], now, video.Id).Value;
        Assert.True(request.RecordTicket(key).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        if (status == HelpdeskTicketStatus.Deleted)
        {
            request.SyncTicket(HelpdeskTicketStatus.InProgress, [new HelpdeskSupportCommentContent("10001", "Lo vimos.", now)], now);
            request.MarkDeletedInJira(now.AddMinutes(5));
        }
        else
        {
            request.SyncTicket(status, [new HelpdeskSupportCommentContent("10001", "Lo vimos.", now)], now, now);
        }

        var reply = HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, "Gracias", now.AddMinutes(1)).Value;

        await factory.InTransactionAsync(services =>
        {
            var files = services.GetRequiredService<IStoredFileRepository>();
            files.Add(capture);
            files.Add(video);
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            services.GetRequiredService<IHelpdeskReplyRepository>().Add(reply);
            return Task.CompletedTask;
        });

        seededRequests.Add(request.Id);
        seededFiles.AddRange([capture.Id, video.Id]);
        return (request.Id, key, [capture.Id, video.Id]);
    }

    private async Task<(HttpClient Client, Guid Id)> AccountAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("helpdesk-del")).Value, null, false, null, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, id);
    }
}
