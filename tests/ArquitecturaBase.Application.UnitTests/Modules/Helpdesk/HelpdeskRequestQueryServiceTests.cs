using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// «Mis pedidos»: sin alcance lee sólo los de quien pide y sin su nombre; «De todos» exige <c>helpdesk.readall</c> y trae
/// quién pidió cada uno; una consulta inválida no llega al lector. El tipo y el estado salen como texto del contrato. El detalle
/// de uno ajeno, sin <c>helpdesk.readall</c>, es 404 y con él se lee sin borrar lo nuevo ajeno; el propio borra lo nuevo y arma la
/// conversación en orden de fecha; una captura sale con su tipo, sin tocar lo nuevo, y sólo para quien ve el pedido.
/// </summary>
public sealed class HelpdeskRequestQueryServiceTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();
    private static readonly DateTime CreatedAt = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly FakePermissionService permissions = new();
    private readonly FakeReader reader = new();
    private readonly FakeRequests requests = new();
    private readonly MemoryPrivateFileStore files = new();
    private readonly FakeUnitOfWork unitOfWork = new();
    private readonly FakeTimeProvider time = new(new DateTimeOffset(CreatedAt.AddDays(3), TimeSpan.Zero));
    private HelpdeskSettingsResponse settings = new(100, 5, 90, 7, 1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_scope_it_reads_only_the_requests_of_the_person_with_who_asked()
    {
        var result = await ListAsync(new ListHelpdeskRequestsRequest());

        Assert.True(result.IsSuccess);
        Assert.Equal([UserId], reader.ListedFor);
        var item = Assert.Single(result.Value.Items);
        Assert.Equal(("SOP-99", "improvement", "Exportar a planilla", CreatedAt, "received", "Ana Pruebas"),
            (item.TicketKey, item.Type, item.Title, item.CreatedAtUtc, item.State, item.RequesterName));
        Assert.Equal((1, 20, 1), (result.Value.Page, result.Value.PageSize, result.Value.TotalCount));
    }

    [Fact]
    public async Task Everyone_without_helpdesk_readall_is_forbidden_and_reads_nothing()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.Request];

        var result = await ListAsync(new ListHelpdeskRequestsRequest { Scope = "all" });

        Assert.Equal(HelpdeskRequestErrors.ReadAllForbidden, result.Error);
        Assert.Equal(ErrorType.Forbidden, result.Error.Type);
        Assert.Empty(reader.ListedFor);
    }

    [Fact]
    public async Task Everyone_with_helpdesk_readall_reads_every_requester_with_who_asked()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.Request, HelpdeskPermissions.ReadAll];

        var result = await ListAsync(new ListHelpdeskRequestsRequest { Scope = "all" });

        Assert.True(result.IsSuccess);
        Assert.Equal([null], reader.ListedFor);
        Assert.Equal("Ana Pruebas", Assert.Single(result.Value.Items).RequesterName);
    }

    [Fact]
    public async Task An_invalid_query_answers_a_validation_error_before_checking_the_scope()
    {
        var result = await ListAsync(new ListHelpdeskRequestsRequest { Scope = "all", States = ["closed"] });

        var error = Assert.IsType<ValidationError>(result.Error);
        Assert.Equal(["state"], error.Errors.Keys);
        Assert.Empty(reader.ListedFor);
    }

    [Fact]
    public async Task The_list_shows_the_ticket_state_and_marks_the_news_of_the_person_for_own_and_followed_requests()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.ReadAll];
        reader.Rows =
        [
            new(Guid.CreateVersion7(), "SOP-1", HelpdeskRequestType.Problem, "Mío con novedades", CreatedAt, HelpdeskRequestState.Received,
                HelpdeskTicketStatus.InProgress, "Ana Pruebas", UserId, true),
            new(Guid.CreateVersion7(), "SOP-2", HelpdeskRequestType.Problem, "Ajeno con novedades", CreatedAt, HelpdeskRequestState.Received,
                HelpdeskTicketStatus.Done, "Bruno Pruebas", Guid.CreateVersion7(), true),
            new(Guid.CreateVersion7(), "SOP-3", HelpdeskRequestType.Problem, "Seguido con novedades", CreatedAt, HelpdeskRequestState.Received,
                HelpdeskTicketStatus.InProgress, "Carla Pruebas", Guid.CreateVersion7(), false, FollowerHasNews: true),
            new(Guid.CreateVersion7(), "SOP-4", HelpdeskRequestType.Problem, "Mío sin novedades", CreatedAt, HelpdeskRequestState.Failed,
                HelpdeskTicketStatus.Done, "Ana Pruebas", UserId, false),
        ];

        var result = await ListAsync(new ListHelpdeskRequestsRequest { Scope = "all" });

        Assert.Equal([("inProgress", true), ("resolved", false), ("inProgress", true), ("failed", false)],
            result.Value.Items.Select(item => (item.State, item.HasNews)));
    }

    [Fact]
    public void A_row_without_news_has_no_has_news_in_the_json_and_one_with_news_has_it()
    {
        var without = System.Text.Json.JsonSerializer.Serialize(new HelpdeskRequestListItemResponse(Guid.CreateVersion7(), null, "problem", "T", CreatedAt, "sending", "Ana Pruebas"),
            System.Text.Json.JsonSerializerOptions.Web);
        var with = System.Text.Json.JsonSerializer.Serialize(new HelpdeskRequestListItemResponse(Guid.CreateVersion7(), null, "problem", "T", CreatedAt, "sending", "Ana Pruebas", true),
            System.Text.Json.JsonSerializerOptions.Web);

        Assert.DoesNotContain("hasNews", without, StringComparison.Ordinal);
        Assert.Contains("\"hasNews\":true", with, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HelpdeskRequestState.Sending, null, "sending")]
    [InlineData(HelpdeskRequestState.Failed, HelpdeskTicketStatus.Done, "failed")]
    [InlineData(HelpdeskRequestState.Received, null, "received")]
    [InlineData(HelpdeskRequestState.Received, HelpdeskTicketStatus.ToDo, "received")]
    [InlineData(HelpdeskRequestState.Received, HelpdeskTicketStatus.InProgress, "inProgress")]
    [InlineData(HelpdeskRequestState.Received, HelpdeskTicketStatus.Done, "resolved")]
    public void The_shown_state_is_the_delivery_until_received_and_then_the_ticket_category(HelpdeskRequestState state,
        HelpdeskTicketStatus? ticket, string expected) =>
        Assert.Equal(expected, HelpdeskRequestCodes.Shown(state, ticket));

    [Fact]
    public async Task The_detail_of_a_request_of_someone_else_without_readall_is_not_found_and_nothing_is_cleared()
    {
        reader.Detail = Detail(Guid.CreateVersion7(), news: CreatedAt);

        var result = await Service().GetAsync(reader.Detail.Id, Ct);

        Assert.Equal(HelpdeskRequestErrors.NotFound, result.Error);
        Assert.Equal(0, unitOfWork.Transactions);
    }

    [Fact]
    public async Task A_request_that_does_not_exist_is_not_found()
    {
        var result = await Service().GetAsync(Guid.CreateVersion7(), Ct);

        Assert.Equal(HelpdeskRequestErrors.NotFound, result.Error);
    }

    [Fact]
    public async Task With_readall_the_detail_of_someone_else_is_read_as_not_mine_and_the_news_stay()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.ReadAll];
        var other = Guid.CreateVersion7();
        reader.Detail = Detail(other, news: CreatedAt);
        var stored = Stored(other, CreatedAt);
        requests.Request = stored;

        var result = await Service().GetAsync(reader.Detail.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.IsMine);
        Assert.Equal(0, unitOfWork.Transactions);
        Assert.Equal(CreatedAt, stored.NewsAtUtc);
    }

    [Fact]
    public async Task Opening_my_request_clears_the_news_only_when_they_are_the_ones_it_read()
    {
        reader.Detail = Detail(UserId, news: CreatedAt);
        var stored = Stored(UserId, CreatedAt);
        requests.Request = stored;

        var result = await Service().GetAsync(reader.Detail.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.IsMine);
        Assert.Null(stored.NewsAtUtc);
        Assert.Equal((1, 1), (unitOfWork.Transactions, unitOfWork.Commits));

        // News that arrived after the read are not the ones the person saw.
        var newer = Stored(UserId, CreatedAt.AddMinutes(5));
        requests.Request = newer;
        await Service().GetAsync(reader.Detail.Id, Ct);

        Assert.Equal(CreatedAt.AddMinutes(5), newer.NewsAtUtc);
    }

    [Fact]
    public async Task Opening_my_request_without_news_does_not_open_a_transaction()
    {
        reader.Detail = Detail(UserId, news: null);

        var result = await Service().GetAsync(reader.Detail.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(0, unitOfWork.Transactions);
    }

    [Fact]
    public async Task The_conversation_mixes_support_and_replies_by_date_then_id_and_a_reply_carries_its_delivery_state()
    {
        var first = new Guid("00000000-0000-7000-8000-000000000001");
        var second = new Guid("00000000-0000-7000-8000-000000000002");
        var noon = CreatedAt.AddHours(1);
        reader.Detail = Detail(UserId, news: null) with
        {
            State = HelpdeskRequestState.Received,
            TicketStatus = HelpdeskTicketStatus.InProgress,
            SupportComments = [new(second, "Del soporte, mismo instante", noon), new(first, "Del soporte, primero", noon.AddHours(2))],
            Replies =
            [
                new(Guid.CreateVersion7(), "Mi respuesta", noon.AddHours(1), HelpdeskReplyState.Sending),
                new(Guid.CreateVersion7(), "Otra", noon.AddHours(3), HelpdeskReplyState.Failed),
            ],
        };

        var detail = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;

        Assert.Equal("inProgress", detail.State);
        Assert.Equal(
            [("Del soporte, mismo instante", "support", (string?)null), ("Mi respuesta", "requester", "sending"),
                ("Del soporte, primero", "support", null), ("Otra", "requester", "failed")],
            detail.Messages.Select(message => (message.Text, message.Author, message.State)));
    }

    [Fact]
    public async Task Messages_of_the_same_instant_keep_a_fixed_order_by_id()
    {
        var low = new Guid("00000000-0000-7000-8000-000000000001");
        var high = new Guid("00000000-0000-7000-8000-000000000002");
        reader.Detail = Detail(UserId, news: null) with
        {
            SupportComments = [new(high, "B", CreatedAt), new(low, "A", CreatedAt)],
        };

        var detail = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;

        Assert.Equal(["A", "B"], detail.Messages.Select(message => message.Text));
    }

    [Fact]
    public async Task A_capture_opens_with_its_type_for_the_owner_follower_open_colleague_and_readall_but_not_closed_foreign_and_leaves_the_news()
    {
        var fileId = Guid.CreateVersion7();
        var other = Guid.CreateVersion7();
        await files.WriteAsync("helpdesk/captura.png", new MemoryStream([1, 2, 3]), "image/png", Ct);
        reader.Capture = new HelpdeskCaptureFileRow(UserId, "helpdesk/captura.png", "image/png");

        var mine = await Captures().OpenAsync(Guid.CreateVersion7(), fileId, Ct);

        permissions.Permissions[UserId] = [HelpdeskPermissions.Request];
        reader.Capture = new HelpdeskCaptureFileRow(other, "helpdesk/captura.png", "image/png",
            HelpdeskRequestState.Received, "SOP-99", HelpdeskTicketStatus.InProgress);
        var openColleague = await Captures().OpenAsync(Guid.CreateVersion7(), fileId, Ct);

        reader.Capture = new HelpdeskCaptureFileRow(other, "helpdesk/captura.png", "image/png",
            HelpdeskRequestState.Received, "SOP-99", HelpdeskTicketStatus.Done);
        var closedForeign = await Captures().OpenAsync(Guid.CreateVersion7(), fileId, Ct);

        reader.Capture = new HelpdeskCaptureFileRow(other, "helpdesk/captura.png", "image/png",
            HelpdeskRequestState.Received, "SOP-99", HelpdeskTicketStatus.Done, IsFollowing: true);
        var followedClosed = await Captures().OpenAsync(Guid.CreateVersion7(), fileId, Ct);

        permissions.Permissions[UserId] = [HelpdeskPermissions.ReadAll];
        reader.Capture = new HelpdeskCaptureFileRow(other, "helpdesk/captura.png", "image/png",
            HelpdeskRequestState.Received, "SOP-99", HelpdeskTicketStatus.Done);
        var all = await Captures().OpenAsync(Guid.CreateVersion7(), fileId, Ct);

        Assert.Equal("image/png", mine.Value.ContentType);
        Assert.Equal(new byte[] { 1, 2, 3 }, ((MemoryStream)mine.Value.Content).ToArray());
        Assert.True(openColleague.IsSuccess);
        Assert.Equal(HelpdeskRequestErrors.NotFound, closedForeign.Error);
        Assert.True(followedClosed.IsSuccess);
        Assert.True(all.IsSuccess);
        Assert.Equal(0, unitOfWork.Transactions);
    }

    [Fact]
    public async Task A_capture_that_is_not_in_the_database_or_not_in_the_storage_is_not_found()
    {
        var absent = await Captures().OpenAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), Ct);
        reader.Capture = new HelpdeskCaptureFileRow(UserId, "helpdesk/perdida.png", "image/png");
        var lost = await Captures().OpenAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), Ct);

        Assert.Equal(HelpdeskRequestErrors.NotFound, absent.Error);
        Assert.Equal(HelpdeskRequestErrors.NotFound, lost.Error);
    }

    [Fact]
    public async Task The_detail_includes_the_video_when_present_and_null_when_absent()
    {
        reader.Detail = Detail(UserId, news: null);
        var withoutVideo = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;
        Assert.Null(withoutVideo.Video);

        var videoId = Guid.CreateVersion7();
        reader.Detail = Detail(UserId, news: null) with { Video = new HelpdeskVideoDetailRow(videoId, "video/mp4", 16) };
        var withVideo = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;
        Assert.Equal(new HelpdeskVideoResponse(videoId, "video/mp4", 16), withVideo.Video);
    }

    [Fact]
    public async Task A_colleague_with_request_permission_sees_an_open_request_with_can_join_and_gets_not_found_for_closed_or_sending_ones()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.Request];
        var colleague = Guid.CreateVersion7();

        reader.Detail = Detail(colleague, news: CreatedAt);
        var open = await Service().GetAsync(reader.Detail.Id, Ct);

        Assert.True(open.IsSuccess);
        Assert.False(open.Value.IsMine);
        Assert.False(open.Value.IsFollowing);
        Assert.True(open.Value.CanJoin);
        Assert.False(open.Value.CanReply);
        Assert.Equal(0, unitOfWork.Transactions);

        reader.Detail = Detail(colleague, news: CreatedAt) with { TicketStatus = HelpdeskTicketStatus.Done };
        var resolved = await Service().GetAsync(reader.Detail.Id, Ct);
        reader.Detail = Detail(colleague, news: CreatedAt) with { TicketStatus = HelpdeskTicketStatus.Deleted };
        var deleted = await Service().GetAsync(reader.Detail.Id, Ct);
        reader.Detail = Detail(colleague, news: null) with { State = HelpdeskRequestState.Sending, TicketKey = null };
        var sending = await Service().GetAsync(reader.Detail.Id, Ct);

        Assert.Equal((HelpdeskRequestErrors.NotFound, HelpdeskRequestErrors.NotFound, HelpdeskRequestErrors.NotFound),
            (resolved.Error, deleted.Error, sending.Error));
    }

    [Fact]
    public async Task A_follower_sees_the_request_even_when_resolved_with_is_following_and_can_reply_and_clears_only_their_own_news()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.Request];
        var owner = Guid.CreateVersion7();
        var stored = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "Lo que pasó.", owner, "Ana Pruebas", "ana@example.com",
            "Pedidos", "/orders", null, "abc1234", [], CreatedAt).Value;
        stored.RecordTicket("SOP-99");
        stored.MarkReceived();
        Assert.True(stored.Join(UserId, "Bruno Pruebas", "bruno@example.com", "Pedidos", "/orders", null, "abc1234", null, CreatedAt).IsSuccess);
        var newsAt = CreatedAt.AddMinutes(10);
        stored.SyncTicket(HelpdeskTicketStatus.Done, [new HelpdeskSupportCommentContent("100", "Listo", newsAt)], newsAt, newsAt);
        requests.Request = stored;

        reader.Detail = Detail(owner, news: newsAt) with
        {
            Id = stored.Id,
            TicketStatus = HelpdeskTicketStatus.Done,
            IsFollowing = true,
            FollowerNewsAtUtc = newsAt,
        };

        var result = await Service().GetAsync(stored.Id, Ct);

        Assert.True(result.IsSuccess);
        Assert.False(result.Value.IsMine);
        Assert.True(result.Value.IsFollowing);
        Assert.False(result.Value.CanJoin);
        Assert.True(result.Value.CanReply);
        Assert.Equal(newsAt, stored.NewsAtUtc);
        Assert.Null(Assert.Single(stored.Followers).NewsAtUtc);
        Assert.Equal((1, 1), (unitOfWork.Transactions, unitOfWork.Commits));
    }

    [Fact]
    public async Task Can_reply_requires_owning_or_following_and_having_a_ticket_and_messages_carry_author_name_is_mine_and_me_too_kind()
    {
        var other = Guid.CreateVersion7();
        reader.Detail = Detail(UserId, news: null) with
        {
            TicketKey = null,
            State = HelpdeskRequestState.Sending,
        };
        var withoutTicket = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;
        Assert.False(withoutTicket.CanReply);

        reader.Detail = Detail(UserId, news: null) with
        {
            TicketStatus = HelpdeskTicketStatus.Deleted,
        };
        var deletedInJira = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;
        Assert.False(deletedInJira.CanReply);

        reader.Detail = Detail(UserId, news: null) with
        {
            SupportComments = [new(Guid.CreateVersion7(), "Del soporte", CreatedAt)],
            Replies =
            [
                new(Guid.CreateVersion7(), "", CreatedAt.AddMinutes(1), HelpdeskReplyState.Sent, HelpdeskReplyKind.MeToo, other, "Bruno Pruebas"),
                new(Guid.CreateVersion7(), "Gracias", CreatedAt.AddMinutes(2), HelpdeskReplyState.Sending, HelpdeskReplyKind.Reply, UserId, "Ana Pruebas"),
            ],
        };
        var withMessages = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;
        Assert.True(withMessages.CanReply);
        Assert.False(withMessages.CanJoin);
        Assert.Equal(
            [
                ("support", "Del soporte", (string?)null, false, (string?)null),
                ("requester", "", "Bruno Pruebas", false, "meToo"),
                ("requester", "Gracias", "Ana Pruebas", true, null),
            ],
            withMessages.Messages.Select(m => (m.Author, m.Text, m.AuthorName, m.IsMine, m.Kind)));
    }

    [Fact]
    public void Optional_detail_and_message_flags_only_serialize_when_present_or_true()
    {
        var plainMessage = new HelpdeskMessageResponse(Guid.CreateVersion7(), "requester", "Hola", CreatedAt, "sent", "Bruno Pruebas");
        var plainDetail = new HelpdeskRequestDetailResponse(Guid.CreateVersion7(), "SOP-1", "problem", "Título", CreatedAt, "received",
            "Bruno Pruebas", false, "Descripción", [], [plainMessage]);
        var json = System.Text.Json.JsonSerializer.Serialize(plainDetail, System.Text.Json.JsonSerializerOptions.Web);

        Assert.DoesNotContain("isFollowing", json, StringComparison.Ordinal);
        Assert.DoesNotContain("canJoin", json, StringComparison.Ordinal);
        Assert.DoesNotContain("canReply", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"kind\"", json, StringComparison.Ordinal);
        Assert.Contains("\"authorName\":\"Bruno Pruebas\"", json, StringComparison.Ordinal);
        // On the message, isMine is false so it is omitted (only the detail's own isMine:false is present).
        var messageJson = System.Text.Json.JsonSerializer.Serialize(plainMessage, System.Text.Json.JsonSerializerOptions.Web);
        Assert.DoesNotContain("isMine", messageJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_request_of_an_account_without_a_name_comes_in_the_list_without_requester_name()
    {
        reader.Rows =
        [
            new(Guid.CreateVersion7(), "SOP-98", HelpdeskRequestType.Problem, "Sin nombre", CreatedAt, HelpdeskRequestState.Received,
                null, "", UserId, false),
            new(Guid.CreateVersion7(), "SOP-97", HelpdeskRequestType.Problem, "En blanco", CreatedAt, HelpdeskRequestState.Received,
                null, "  ", UserId, false),
        ];

        var result = await ListAsync(new ListHelpdeskRequestsRequest());

        Assert.All(result.Value.Items, item => Assert.Null(item.RequesterName));
        var json = System.Text.Json.JsonSerializer.Serialize(result.Value.Items[0], System.Text.Json.JsonSerializerOptions.Web);
        Assert.DoesNotContain("requesterName", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_request_and_messages_of_accounts_without_a_name_come_in_the_detail_without_requester_name_or_author_name()
    {
        reader.Detail = Detail(UserId, news: null) with
        {
            RequesterName = "",
            Replies =
            [
                new(Guid.CreateVersion7(), "Gracias", CreatedAt.AddMinutes(1), HelpdeskReplyState.Sending, HelpdeskReplyKind.Reply, UserId, ""),
                new(Guid.CreateVersion7(), "", CreatedAt.AddMinutes(2), HelpdeskReplyState.Sent, HelpdeskReplyKind.MeToo, Guid.CreateVersion7(), ""),
            ],
        };

        var detail = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;

        Assert.Null(detail.RequesterName);
        Assert.Equal([(null, true), (null, false)], detail.Messages.Select(message => (message.AuthorName, message.IsMine)));
        var json = System.Text.Json.JsonSerializer.Serialize(detail, System.Text.Json.JsonSerializerOptions.Web);
        Assert.DoesNotContain("requesterName", json, StringComparison.Ordinal);
        Assert.DoesNotContain("authorName", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Shown_state_maps_deleted_in_jira_to_deleted()
    {
        Assert.Equal("deleted", HelpdeskRequestCodes.Shown(HelpdeskRequestState.Received, HelpdeskTicketStatus.Deleted));
    }

    private static HelpdeskRequestDetailRow Detail(Guid requester, DateTime? news) =>
        new(Guid.CreateVersion7(), "SOP-99", HelpdeskRequestType.Problem, "No guarda", "Lo que pasó.", CreatedAt, HelpdeskRequestState.Received,
            null, requester, "Ana Pruebas", news, [], [], []);

    // A received request with news at the given instant: a ticket that moved to «En curso» at that time.
    private static HelpdeskRequest Stored(Guid requester, DateTime newsAtUtc)
    {
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda", "Lo que pasó.", requester, "Ana Pruebas", "ana@example.com",
            "Pedidos", "/orders", null, "abc1234", [], CreatedAt).Value;
        request.RecordTicket("SOP-99");
        request.MarkReceived();
        request.SyncTicket(HelpdeskTicketStatus.InProgress, [], newsAtUtc);
        return request;
    }

    private HelpdeskRequestQueryService Service() =>
        new(RequestValidators.For(new ListHelpdeskRequestsRequestValidator()), new FakeCurrentUser { UserId = UserId },
            new HelpdeskAccessPolicy(permissions), reader, requests, new FakeSettings(() => settings), unitOfWork, time);

    private HelpdeskCaptureService Captures() =>
        new(new FakeCurrentUser { UserId = UserId }, new HelpdeskAccessPolicy(permissions), reader, files,
            new UnusedPlaybackToken(), NullLogger<HelpdeskCaptureService>.Instance);

    private sealed class UnusedPlaybackToken : IHelpdeskPlaybackToken
    {
        public string Issue(Guid actorUserId, Guid requestId, Guid fileId) => throw new NotSupportedException();
    }

    [Fact]
    public async Task My_resolved_problem_asks_whether_it_was_fixed_only_within_the_days_of_the_settings_and_until_answered()
    {
        var now = time.GetUtcNow().UtcDateTime;
        reader.Detail = Detail(UserId, news: null) with { TicketStatus = HelpdeskTicketStatus.Done, ClosedAtUtc = now.AddDays(-2) };
        Assert.True((await Service().GetAsync(reader.Detail.Id, Ct)).Value.CanConfirm);

        settings = new HelpdeskSettingsResponse(100, 5, 90, 2, 2);
        Assert.False((await Service().GetAsync(reader.Detail.Id, Ct)).Value.CanConfirm);

        settings = new HelpdeskSettingsResponse(100, 5, 90, 7, 3);
        reader.Detail = reader.Detail with { ConfirmedAtUtc = now.AddDays(-1) };
        Assert.False((await Service().GetAsync(reader.Detail.Id, Ct)).Value.CanConfirm);

        permissions.Permissions[UserId] = [HelpdeskPermissions.ReadAll];
        reader.Detail = Detail(Guid.CreateVersion7(), news: null) with { TicketStatus = HelpdeskTicketStatus.Done, ClosedAtUtc = now.AddDays(-2) };
        Assert.False((await Service().GetAsync(reader.Detail.Id, Ct)).Value.CanConfirm);
    }

    [Fact]
    public async Task A_system_request_says_its_origin_and_kinds_and_offers_no_join_reply_or_confirmation()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.ReadAll];
        var recurred = new HelpdeskReplyRow(Guid.CreateVersion7(), "Volvió a pasar.", CreatedAt.AddHours(1), HelpdeskReplyState.Sent,
            HelpdeskReplyKind.Recurred);
        reader.Detail = Detail(UserId, news: null) with
        {
            RequesterUserId = null,
            RequesterName = "",
            Origin = HelpdeskRequestOrigin.System,
            Replies = [recurred],
        };

        var open = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;
        reader.Detail = reader.Detail with { IsFollowing = true };
        var followed = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;

        Assert.Equal(("system", false, false, false), (open.Origin, open.CanJoin, open.CanReply, open.CanConfirm));
        Assert.False(followed.CanReply);
        var message = Assert.Single(open.Messages);
        Assert.Equal(("requester", "recurred", (string?)null, false), (message.Author, message.Kind, message.AuthorName, message.IsMine));
    }

    [Fact]
    public async Task The_list_says_the_origin_of_a_system_or_whatsapp_request_and_nothing_for_one_from_the_app()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.ReadAll];
        var app = reader.Rows[0];
        reader.Rows = [app, app with { Id = Guid.CreateVersion7(), Origin = HelpdeskRequestOrigin.System, RequesterUserId = null, RequesterName = "" },
            app with { Id = Guid.CreateVersion7(), Origin = HelpdeskRequestOrigin.WhatsApp }];

        var result = await ListAsync(new ListHelpdeskRequestsRequest { Scope = "all" });

        Assert.Equal([null, "system", "whatsapp"], result.Value.Items.Select(item => item.Origin));
    }

    private Task<Result<PagedResult<HelpdeskRequestListItemResponse>>> ListAsync(ListHelpdeskRequestsRequest request) =>
        Service().ListAsync(request, Ct);

    private sealed class FakeSettings(Func<HelpdeskSettingsResponse> current) : IHelpdeskSettingsReader
    {
        public Task<HelpdeskSettingsResponse> FindAsync(CancellationToken cancellationToken) => Task.FromResult(current());
    }

    private sealed class FakeReader : IHelpdeskRequestReader
    {
        /// <summary>De quién pidió la lista cada lectura: el id de la persona, o null para todos.</summary>
        public List<Guid?> ListedFor { get; } = [];

        public HelpdeskRequestDetailRow? Detail { get; set; }

        public HelpdeskCaptureFileRow? Capture { get; set; }

        /// <summary>Lo que devuelve la lista: por omisión, un pedido recibido de «Ana Pruebas».</summary>
        public List<HelpdeskRequestRow> Rows { get; set; } =
        [
            new(Guid.CreateVersion7(), "SOP-99", HelpdeskRequestType.Improvement, "Exportar a planilla", CreatedAt, HelpdeskRequestState.Received,
                null, "Ana Pruebas", UserId, false),
        ];

        public Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The list does not read one request.");

        public Task<PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, Guid viewerUserId, CancellationToken cancellationToken)
        {
            ListedFor.Add(requesterUserId);
            return Task.FromResult(new PagedResult<HelpdeskRequestRow>(Rows, request.Page, request.PageSize, Rows.Count));
        }

        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The list does not dispatch.");

        public Task<IReadOnlyList<Guid>> ListDueReplyIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The doubles do not list replies.");

        public Task<bool> ExistsFailedAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("The list does not check the health.");

        public Task<IReadOnlyList<HelpdeskAttachmentFileRow>> ListAttachmentFilesAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The list does not dispatch.");

        public Task<HelpdeskVideoFileRow?> FindVideoFileAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The list does not dispatch.");

        public Task<HelpdeskRequestDetailRow?> FindDetailAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) =>
            Task.FromResult(Detail is { } detail && detail.Id == requestId ? detail : null);

        public Task<HelpdeskCaptureFileRow?> FindCaptureAsync(Guid requestId, Guid fileId, Guid viewerUserId, CancellationToken cancellationToken) =>
            Task.FromResult(Capture);

        public Task<HelpdeskRequestSyncTargetRow?> FindSyncTargetAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The list does not apply queries.");

        public Task<HelpdeskProposalRequestRow?> FindByProposalIdAsync(Guid proposalId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DateTime>> ListRecentCreationTimesAsync(Guid requesterUserId, DateTime sinceExclusiveUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskSimilarRequestRow>> ListSimilarAsync(IReadOnlyList<string> terms, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeRequests : IHelpdeskRequestRepository
    {
        public HelpdeskRequest? Request { get; set; }

        public void Add(HelpdeskRequest request) => throw new NotSupportedException("The detail does not create requests.");

        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) => Task.FromResult(Request);

        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The detail does not dispatch.");

        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The detail does not sync.");

        public Task LockAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The detail does not delete requests.");

        public Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The detail does not delete requests.");

        public Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockSystemFailureAsync(string fingerprint, DateTime dayUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
