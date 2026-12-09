using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Files;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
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
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// El detalle de un pedido y sus capturas por HTTP sobre PostgreSQL: 401, 403, 404 apagado, inexistente y ajeno; con
/// <c>helpdesk.readall</c> se lee uno ajeno como no propio y sin borrar lo nuevo; abrir el propio borra lo nuevo en la base; la
/// conversación sale en orden con el estado de cada respuesta; la captura sale con sus bytes y su tipo, y la de otro pedido es
/// 404. Exporta el detalle de un pedido en curso con un comentario del soporte y una respuesta. Cada test borra lo que sembró.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskRequestDetailTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Requests = "/api/helpdesk/requests";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    private readonly List<Guid> seeded = [];
    private readonly List<Guid> seededFiles = [];
    private readonly MemoryBrandFiles files = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The Api of the test, with the in-memory store the captures are read from, over the database of the factory.
    private WebApplicationFactory<Program> host = null!;

    public ValueTask InitializeAsync()
    {
        host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPrivateFileStore>();
            services.AddSingleton<IPrivateFileStore>(files);
        }));
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        await host.DisposeAsync();
        await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            db.RemoveRange(await db.Set<HelpdeskRequest>().Where(request => seeded.Contains(request.Id)).ToListAsync(Ct));
            await db.SaveChangesAsync(Ct);
            db.RemoveRange(await db.Set<StoredFile>().Where(file => seededFiles.Contains(file.Id)).ToListAsync(Ct));
        });
    }

    [Fact]
    public async Task The_detail_answers_401_without_a_session_403_without_permission_404_when_off_and_for_a_missing_request()
    {
        using var anonymous = host.CreateClient();
        var (outsider, _) = await AccountAsync(host, []);
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var request = await SeedAsync(personId);
        await using var off = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));
        var (offPerson, _) = await AccountAsync(off, [HelpdeskPermissions.Request]);

        using var withoutSession = await anonymous.GetAsync($"{Requests}/{request.Id}", Ct);
        using var withoutPermission = await outsider.GetAsync($"{Requests}/{request.Id}", Ct);
        using var moduleOff = await offPerson.GetAsync($"{Requests}/{request.Id}", Ct);
        using var missing = await person.GetAsync($"{Requests}/{Guid.NewGuid()}", Ct);
        using var mine = await person.GetAsync($"{Requests}/{request.Id}", Ct);

        Assert.Equal(
            (HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.OK),
            (withoutSession.StatusCode, withoutPermission.StatusCode, moduleOff.StatusCode, missing.StatusCode, mine.StatusCode));
        Assert.Equal("Helpdesk.Request.NotFound", (await missing.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.Contains("no-store", mine.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_colleague_opens_an_open_request_with_can_join_gets_404_on_resolved_or_sending_and_readall_still_reads_all_without_clearing_news()
    {
        var (owner, ownerId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var (colleague, _) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var (reader, _) = await AccountAsync(host, [HelpdeskPermissions.ReadAll]);
        var openRequest = await SeedAsync(ownerId, news: true);
        var resolvedRequest = await SeedStateAsync(ownerId, HelpdeskRequestState.Received, HelpdeskTicketStatus.Done, news: true);
        var sendingRequest = await SeedStateAsync(ownerId, HelpdeskRequestState.Sending, ticketStatus: null, news: false);

        using var colleagueOpen = await colleague.GetAsync($"{Requests}/{openRequest.Id}", Ct);
        await ResponseContractCapture.WriteAsync(colleagueOpen, "helpdesk-request-detail-colleague", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
        using var colleagueOpenCapture = await colleague.GetAsync($"{Requests}/{openRequest.Id}/captures/{openRequest.FileIds[0]}", Ct);

        using var colleagueResolved = await colleague.GetAsync($"{Requests}/{resolvedRequest.Id}", Ct);
        using var colleagueResolvedCapture = await colleague.GetAsync($"{Requests}/{resolvedRequest.Id}/captures/{resolvedRequest.FileIds[0]}", Ct);
        using var colleagueSending = await colleague.GetAsync($"{Requests}/{sendingRequest.Id}", Ct);
        using var colleagueSendingCapture = await colleague.GetAsync($"{Requests}/{sendingRequest.Id}/captures/{sendingRequest.FileIds[0]}", Ct);

        using var readResolved = await reader.GetAsync($"{Requests}/{resolvedRequest.Id}", Ct);
        using var readOpen = await reader.GetAsync($"{Requests}/{openRequest.Id}", Ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (colleagueOpen.StatusCode, colleagueOpenCapture.StatusCode));
        var openDetail = await colleagueOpen.ReadJsonAsync();
        Assert.False(openDetail.GetProperty("isMine").GetBoolean());
        Assert.Equal("Ana Pruebas", openDetail.GetProperty("requesterName").GetString());
        Assert.True(openDetail.GetProperty("canJoin").GetBoolean());
        Assert.False(openDetail.TryGetProperty("isFollowing", out _));
        Assert.False(openDetail.TryGetProperty("canReply", out _));

        Assert.Equal(
            (HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound),
            (colleagueResolved.StatusCode, colleagueResolvedCapture.StatusCode, colleagueSending.StatusCode, colleagueSendingCapture.StatusCode));

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (readResolved.StatusCode, readOpen.StatusCode));
        var resolvedDetail = await readResolved.ReadJsonAsync();
        Assert.False(resolvedDetail.GetProperty("isMine").GetBoolean());
        Assert.False(resolvedDetail.TryGetProperty("canJoin", out _));
        Assert.NotNull((await StoredAsync(openRequest.Id)).NewsAtUtc);
        Assert.NotNull((await StoredAsync(resolvedRequest.Id)).NewsAtUtc);

        using var opened = await owner.GetAsync($"{Requests}/{openRequest.Id}", Ct);

        Assert.True((await opened.ReadJsonAsync()).GetProperty("isMine").GetBoolean());
        Assert.Null((await StoredAsync(openRequest.Id)).NewsAtUtc);
    }

    [Fact]
    public async Task A_followed_request_opens_with_is_following_can_reply_and_multi_person_messages_and_clears_only_the_follower_news()
    {
        var (_, ownerId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var (follower, followerId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var ticket = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999);
        var capture = NewFile(ownerId);
        await files.WriteOnceAsync(capture.StorageKey, new MemoryStream(Png), "image/png", Ct);
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "Error al guardar cambios",
            "Toco Guardar y aparece un mensaje inesperado.", ownerId, "Ana Pruebas", "ana@example.com",
            "Formularios", "/forms", null, "abc1234", [capture.Id], now).Value;
        Assert.True(request.RecordTicket(ticket).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var adhesion = request.Join(followerId, "Bruno Pruebas", "bruno@example.com", "Formularios", "/forms", null,
            "abc1234", "Me pasa también desde hoy a la mañana.", factory.Clock.GetUtcNow().UtcDateTime).Value;
        adhesion.MarkSent("20001");
        request.SyncTicket(HelpdeskTicketStatus.InProgress,
            [new HelpdeskSupportCommentContent("10001", "Identificamos la causa y estamos preparando el arreglo.", now.AddMinutes(2))],
            now.AddMinutes(2));

        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IStoredFileRepository>().Add(capture);
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            services.GetRequiredService<IHelpdeskReplyRepository>().Add(adhesion);
            return Task.CompletedTask;
        });

        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        var ownerReply = HelpdeskReply.Create(request, ownerId, "Ana Pruebas", "Avísenme cuando esté disponible.",
            factory.Clock.GetUtcNow().UtcDateTime).Value;
        ownerReply.MarkSent("20002");
        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskReplyRepository>().Add(ownerReply);
            return Task.CompletedTask;
        });

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var followerReply = HelpdeskReply.Create(request, followerId, "Bruno Pruebas", "Quedo atento también.",
            factory.Clock.GetUtcNow().UtcDateTime).Value;
        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskReplyRepository>().Add(followerReply);
            return Task.CompletedTask;
        });
        seeded.Add(request.Id);
        seededFiles.Add(capture.Id);

        using var response = await follower.GetAsync($"{Requests}/{request.Id}", Ct);
        await ResponseContractCapture.WriteAsync(response, "helpdesk-request-detail-followed", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.ReadJsonAsync();
        Assert.False(detail.GetProperty("isMine").GetBoolean());
        Assert.True(detail.GetProperty("isFollowing").GetBoolean());
        Assert.True(detail.GetProperty("canReply").GetBoolean());
        Assert.False(detail.TryGetProperty("canJoin", out _));
        var messages = detail.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal(4, messages.Length);
        Assert.Equal(("requester", "Bruno Pruebas", true, "meToo"),
            (messages[0].GetProperty("author").GetString(), messages[0].GetProperty("authorName").GetString(),
                messages[0].GetProperty("isMine").GetBoolean(), messages[0].GetProperty("kind").GetString()));
        Assert.Equal(("support", false),
            (messages[1].GetProperty("author").GetString(), messages[1].TryGetProperty("authorName", out _)));
        Assert.Equal(("requester", "Ana Pruebas", false, false),
            (messages[2].GetProperty("author").GetString(), messages[2].GetProperty("authorName").GetString(),
                messages[2].TryGetProperty("isMine", out _), messages[2].TryGetProperty("kind", out _)));
        Assert.Equal(("requester", "Bruno Pruebas", true, false),
            (messages[3].GetProperty("author").GetString(), messages[3].GetProperty("authorName").GetString(),
                messages[3].GetProperty("isMine").GetBoolean(), messages[3].TryGetProperty("kind", out _)));

        Assert.NotNull((await StoredAsync(request.Id)).NewsAtUtc);
        var followerStored = await factory.InTransactionAsync(async services =>
            await services.GetRequiredService<ApplicationDbContext>().Set<HelpdeskRequestFollower>().AsNoTracking()
                .SingleAsync(f => f.RequestId == request.Id && f.UserId == followerId, Ct));
        Assert.Null(followerStored.NewsAtUtc);
    }

    [Fact]
    public async Task The_detail_brings_the_shown_state_the_captures_in_order_and_the_conversation_by_date_with_the_state_of_each_reply()
    {
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var request = await SeedAsync(personId, news: true, conversation: true);

        using var response = await person.GetAsync($"{Requests}/{request.Id}", Ct);
        await ResponseContractCapture.WriteAsync(response, "helpdesk-request-detail", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.ReadJsonAsync();
        Assert.Equal(("inProgress", "improvement", "Exportar a planilla", "Lo que necesito es exportar."),
            (detail.GetProperty("state").GetString(), detail.GetProperty("type").GetString(), detail.GetProperty("title").GetString(),
                detail.GetProperty("description").GetString()));
        Assert.Equal(request.TicketKey, detail.GetProperty("ticketKey").GetString());
        Assert.Equal(
            request.FileIds.Select(id => (id, "image/png")),
            detail.GetProperty("captures").EnumerateArray().Select(capture => (capture.GetProperty("id").GetGuid(), capture.GetProperty("contentType").GetString()!)));
        Assert.False(detail.TryGetProperty("video", out _));
        Assert.True(detail.GetProperty("canReply").GetBoolean());
        var messages = detail.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal(
            [("support", "Ya lo estamos viendo", (string?)null, (string?)null, false),
                ("requester", "Gracias, quedo atenta", "sending", "Ana Pruebas", true)],
            messages.Select(message => (
                message.GetProperty("author").GetString()!,
                message.GetProperty("text").GetString()!,
                message.TryGetProperty("state", out var state) && state.ValueKind == JsonValueKind.String ? state.GetString() : null,
                message.TryGetProperty("authorName", out var authorName) ? authorName.GetString() : null,
                message.TryGetProperty("isMine", out var isMine) && isMine.GetBoolean())));
    }

    [Fact]
    public async Task A_capture_opens_with_its_bytes_and_type_without_clearing_the_news_and_one_of_another_request_is_404()
    {
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var request = await SeedAsync(personId, news: true);
        var other = await SeedAsync(personId);

        using var response = await person.GetAsync($"{Requests}/{request.Id}/captures/{request.FileIds[0]}", Ct);
        using var ofOther = await person.GetAsync($"{Requests}/{request.Id}/captures/{other.FileIds[0]}", Ct);
        using var unknown = await person.GetAsync($"{Requests}/{request.Id}/captures/{Guid.NewGuid()}", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(Png, await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (ofOther.StatusCode, unknown.StatusCode));
        Assert.NotNull((await StoredAsync(request.Id)).NewsAtUtc);
    }

    [Fact]
    public async Task The_openapi_document_declares_the_detail_and_the_capture()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);

        var detail = document.GetProperty("paths").GetProperty(Requests + "/{id}").GetProperty("get").GetProperty("responses");
        Assert.True(detail.TryGetProperty("404", out _));
        Assert.Contains("HelpdeskRequestDetailResponse",
            detail.GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString(),
            StringComparison.Ordinal);
        var capture = document.GetProperty("paths").GetProperty(Requests + "/{id}/captures/{fileId}").GetProperty("get").GetProperty("responses");
        Assert.True(capture.TryGetProperty("404", out _));
        Assert.True(capture.GetProperty("200").GetProperty("content").TryGetProperty("image/png", out _));
        Assert.True(capture.GetProperty("200").GetProperty("content").TryGetProperty("video/mp4", out _));
    }

    [Fact]
    public async Task The_detail_exposes_the_video_and_the_capture_route_serves_byte_ranges_from_azurite_with_206()
    {
        await using var emulator = new AzuriteFixture();
        await emulator.StartAsync(Ct);

        await using var azuriteHost = factory.WithWebHostBuilder(builder => builder
            .UseSetting("FileStorage:Enabled", "true")
            .UseSetting("FileStorage:ContentContainer", "files-content")
            .UseSetting("FileStorage:CredentialMode", "ConnectionString")
            .UseSetting("FileStorage:ConnectionString", emulator.ConnectionString));

        var (person, personId) = await AccountAsync(azuriteHost, [HelpdeskPermissions.Request]);
        using var client = person;

        byte[] mp4 = [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2', 1, 2, 3, 4];
        var videoKey = HelpdeskRequest.VideoKeyFor(personId, Guid.CreateVersion7());
        await using (var videoStream = new MemoryStream(mp4))
        {
            await azuriteHost.Services.GetRequiredService<IPrivateFileStore>()
                .WriteOnceAsync(videoKey, videoStream, "video/mp4", Ct);
        }

        var videoFile = StoredFile.Create(personId, "video.mp4", "video/mp4", mp4.Length, "", videoKey, null);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var request = HelpdeskRequest.Create(
            HelpdeskRequestType.Problem,
            "El botón no responde",
            "Grabé el video del problema.",
            personId,
            "Ana Pruebas",
            "ana@example.com",
            "Pedidos",
            "/orders",
            null,
            "abc1234",
            [],
            now,
            videoFile.Id).Value;
        request.RecordTicket("SOP-" + Random.Shared.Next(10_000_000, 99_999_999));
        request.MarkReceived();

        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IStoredFileRepository>().Add(videoFile);
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        seeded.Add(request.Id);
        seededFiles.Add(videoFile.Id);

        using var detailResponse = await client.GetAsync($"{Requests}/{request.Id}", Ct);
        await ResponseContractCapture.WriteAsync(detailResponse, "helpdesk-request-detail-video", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
        Assert.Equal(HttpStatusCode.OK, detailResponse.StatusCode);
        var detail = await detailResponse.ReadJsonAsync();
        var video = detail.GetProperty("video");
        Assert.Equal((videoFile.Id, "video/mp4"), (video.GetProperty("id").GetGuid(), video.GetProperty("contentType").GetString()));

        using var rangeRequest = new HttpRequestMessage(HttpMethod.Get, $"{Requests}/{request.Id}/captures/{videoFile.Id}");
        rangeRequest.Headers.Range = new RangeHeaderValue(4, 7);
        using var rangeResponse = await client.SendAsync(rangeRequest, Ct);

        Assert.Equal(HttpStatusCode.PartialContent, rangeResponse.StatusCode);
        Assert.Equal("video/mp4", rangeResponse.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", rangeResponse.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal(new ContentRangeHeaderValue(4, 7, mp4.Length), rangeResponse.Content.Headers.ContentRange);
        Assert.Equal("ftyp"u8.ToArray(), await rangeResponse.Content.ReadAsByteArrayAsync(Ct));

        Assert.Equal(mp4.LongLength, video.GetProperty("size").GetInt64());
        var playbackPath = $"{Requests}/{request.Id}/captures/{videoFile.Id}";
        using var browser = azuriteHost.CreateClient();
        using var anonymousGrant = await browser.PostAsync($"{playbackPath}/playback", content: null, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousGrant.StatusCode);

        using var play = await client.PostAsync($"{playbackPath}/playback", content: null, Ct);
        Assert.Equal(HttpStatusCode.NoContent, play.StatusCode);
        var setCookie = Assert.Single(play.Headers.GetValues("Set-Cookie"));
        Assert.Contains($"path={playbackPath}", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("max-age=600", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", setCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", setCookie, StringComparison.OrdinalIgnoreCase);
        var cookie = setCookie.Split(';', 2)[0];

        using var bareRange = await BrowserRangeAsync(playbackPath, null);
        Assert.Equal(HttpStatusCode.Unauthorized, bareRange.StatusCode);

        using var browserRange = await BrowserRangeAsync(playbackPath, cookie);
        Assert.Equal(HttpStatusCode.PartialContent, browserRange.StatusCode);
        Assert.Equal(new ContentRangeHeaderValue(4, 7, mp4.Length), browserRange.Content.Headers.ContentRange);
        Assert.Equal("ftyp"u8.ToArray(), await browserRange.Content.ReadAsByteArrayAsync(Ct));

        using var otherPath = await BrowserRangeAsync($"{Requests}/{request.Id}/captures/{Guid.CreateVersion7()}", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, otherPath.StatusCode);

        async Task<HttpResponseMessage> BrowserRangeAsync(string path, string? grant)
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, path);
            message.Headers.Range = new RangeHeaderValue(4, 7);
            if (grant is not null) message.Headers.Add("Cookie", grant);
            return await browser.SendAsync(message, Ct);
        }

    }

    [Fact]
    public async Task The_detail_of_a_channel_request_exposes_its_whatsapp_origin_while_app_requests_omit_it()
    {
        var (person, personId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var appRequest = await SeedAsync(personId);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var capture = NewFile(personId);
        await files.WriteOnceAsync(capture.StorageKey, new MemoryStream(Png), "image/png", Ct);
        var channelRequest = HelpdeskRequest.CreateFromChannel(
            HelpdeskRequestType.Problem,
            "No abre el listado",
            "Al entrar queda cargando y muestra un error.",
            personId,
            "Ana Pruebas",
            "ana@example.com",
            HelpdeskRequestOrigin.WhatsApp,
            Guid.CreateVersion7(),
            "abc1234",
            [capture.Id],
            now).Value;
        Assert.True(channelRequest.RecordTicket("SOP-" + Random.Shared.Next(10_000_000, 99_999_999)).IsSuccess);
        Assert.True(channelRequest.MarkReceived().IsSuccess);

        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IStoredFileRepository>().Add(capture);
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(channelRequest);
            return Task.CompletedTask;
        });
        seeded.Add(channelRequest.Id);
        seededFiles.Add(capture.Id);

        using var appResponse = await person.GetAsync($"{Requests}/{appRequest.Id}", Ct);
        Assert.False((await appResponse.ReadJsonAsync()).TryGetProperty("origin", out _));

        using var channelResponse = await person.GetAsync($"{Requests}/{channelRequest.Id}", Ct);
        await ResponseContractCapture.WriteAsync(channelResponse, "helpdesk-request-detail-whatsapp", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

        Assert.Equal(HttpStatusCode.OK, channelResponse.StatusCode);
        var detail = await channelResponse.ReadJsonAsync();
        Assert.Equal(("whatsapp", "problem", "received", "No abre el listado"),
            (detail.GetProperty("origin").GetString(), detail.GetProperty("type").GetString(),
                detail.GetProperty("state").GetString(), detail.GetProperty("title").GetString()));
        Assert.Equal(capture.Id, Assert.Single(detail.GetProperty("captures").EnumerateArray()).GetProperty("id").GetGuid());
    }

    [Fact]
    public async Task A_request_and_a_reply_of_an_account_without_a_name_come_without_requester_name_or_author_name()
    {
        var (requester, requesterId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No carga la lista de pedidos",
            "Entro a Pedidos y la lista queda en blanco.", requesterId, "", "persona@example.com", "Pedidos", "/orders", null, "abc1234", [],
            now).Value;
        Assert.True(request.RecordTicket("SOP-" + Random.Shared.Next(10_000_000, 99_999_999)).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        request.SyncTicket(HelpdeskTicketStatus.InProgress,
            [new HelpdeskSupportCommentContent("10001", "Ya lo estamos viendo.", now.AddMinutes(1))], now.AddMinutes(1));
        request.MarkSeen();
        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        seeded.Add(request.Id);
        // The dates are the ones the interceptor puts: the reply goes after the comment of the support.
        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        var reply = HelpdeskReply.Create(request, requesterId, "", "Gracias, quedo atento.", factory.Clock.GetUtcNow().UtcDateTime).Value;
        reply.MarkSent("20001");
        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskReplyRepository>().Add(reply);
            return Task.CompletedTask;
        });

        using var response = await requester.GetAsync($"{Requests}/{request.Id}", Ct);
        await ResponseContractCapture.WriteAsync(response, "helpdesk-request-detail-unnamed", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var detail = await response.ReadJsonAsync();
        Assert.True(detail.GetProperty("isMine").GetBoolean());
        Assert.False(detail.TryGetProperty("requesterName", out _));
        Assert.Equal(
            [("support", false, false), ("requester", false, true)],
            detail.GetProperty("messages").EnumerateArray().Select(message => (message.GetProperty("author").GetString(),
                message.TryGetProperty("authorName", out _), message.TryGetProperty("isMine", out _))));
    }

    private sealed record Seeded(Guid Id, string TicketKey, Guid[] FileIds);

    // A received request of the person with two screenshots; with news, one that moved to «En curso»; with a conversation, also a
    // comment of the support and a reply of the person.
    private async Task<Seeded> SeedAsync(Guid requester, bool news = false, bool conversation = false)
    {
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var ticket = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999);
        var stored = new[] { NewFile(requester), NewFile(requester) };
        foreach (var file in stored) await files.WriteOnceAsync(file.StorageKey, new MemoryStream(Png), "image/png", Ct);
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Improvement, "Exportar a planilla", "Lo que necesito es exportar.", requester,
            "Ana Pruebas", "ana@example.com", "Pedidos", "/orders", null, "abc1234", [.. stored.Select(file => file.Id)], now).Value;
        Assert.True(request.RecordTicket(ticket).IsSuccess);
        Assert.True(request.MarkReceived().IsSuccess);
        if (news || conversation)
        {
            request.SyncTicket(HelpdeskTicketStatus.InProgress,
                conversation ? [new HelpdeskSupportCommentContent("10001", "Ya lo estamos viendo", now.AddMinutes(1))] : [], now.AddMinutes(1));
        }

        if (!news && conversation) request.MarkSeen();
        if (news && !conversation) Assert.NotNull(request.NewsAtUtc);
        // The date of the reply is the one the interceptor puts: the clock goes past the comment of the support.
        if (conversation) factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await factory.InTransactionAsync(services =>
        {
            var fileRepository = services.GetRequiredService<IStoredFileRepository>();
            foreach (var file in stored) fileRepository.Add(file);
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            if (conversation)
            {
                var reply = HelpdeskReply.Create(request, request.RequesterUserId!.Value, request.RequesterName, "Gracias, quedo atenta", now.AddMinutes(2)).Value;
                services.GetRequiredService<IHelpdeskReplyRepository>().Add(reply);
            }

            return Task.CompletedTask;
        });
        seeded.Add(request.Id);
        seededFiles.AddRange(stored.Select(file => file.Id));
        return new Seeded(request.Id, ticket, [.. stored.Select(file => file.Id)]);
    }

    private async Task<Seeded> SeedStateAsync(Guid requester, HelpdeskRequestState state, HelpdeskTicketStatus? ticketStatus, bool news)
    {
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var ticket = "SOP-" + Random.Shared.Next(10_000_000, 99_999_999);
        var stored = new[] { NewFile(requester) };
        await files.WriteOnceAsync(stored[0].StorageKey, new MemoryStream(Png), "image/png", Ct);
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "Lo que pasó.", requester,
            "Ana Pruebas", "ana@example.com", "Pedidos", "/orders", null, "abc1234", [stored[0].Id], now).Value;
        if (state == HelpdeskRequestState.Received)
        {
            Assert.True(request.RecordTicket(ticket).IsSuccess);
            Assert.True(request.MarkReceived().IsSuccess);
            if (ticketStatus is not null || news)
            {
                request.SyncTicket(ticketStatus ?? HelpdeskTicketStatus.ToDo, [], now.AddMinutes(1),
                    ticketStatus == HelpdeskTicketStatus.Done ? now.AddMinutes(1) : null);
                if (!news) request.MarkSeen();
            }
        }

        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IStoredFileRepository>().Add(stored[0]);
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        seeded.Add(request.Id);
        seededFiles.Add(stored[0].Id);
        return new Seeded(request.Id, ticket, [stored[0].Id]);
    }

    private static StoredFile NewFile(Guid owner) =>
        StoredFile.Create(owner, "captura.png", "image/png", Png.Length, new string('0', 64), "tests/helpdesk/" + Guid.CreateVersion7().ToString("N"), null);

    private async Task<HelpdeskRequest> StoredAsync(Guid id) => await factory.InTransactionAsync(async services =>
        await services.GetRequiredService<ApplicationDbContext>().Set<HelpdeskRequest>().AsNoTracking().SingleAsync(request => request.Id == id, Ct));

    // The account is created in the database of the shared factory, which the hosts made with WithWebHostBuilder also use. Every
    // host reads the captures from the in-memory store of the test.
    private async Task<(HttpClient Client, Guid Id)> AccountAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("helpdesk-detail")).Value, null, false, null, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, id);
    }
}
