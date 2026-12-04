using ArquitecturaBase.Application.Common.Pagination;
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

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_scope_it_reads_only_the_requests_of_the_person_without_who_asked()
    {
        var result = await ListAsync(new ListHelpdeskRequestsRequest());

        Assert.True(result.IsSuccess);
        Assert.Equal([UserId], reader.ListedFor);
        var item = Assert.Single(result.Value.Items);
        Assert.Equal(("SOP-99", "improvement", "Exportar a planilla", CreatedAt, "received", (string?)null),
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
        var result = await ListAsync(new ListHelpdeskRequestsRequest { Scope = "all", State = "closed" });

        var error = Assert.IsType<ValidationError>(result.Error);
        Assert.Equal(["state"], error.Errors.Keys);
        Assert.Empty(reader.ListedFor);
    }

    [Fact]
    public async Task The_list_shows_the_ticket_state_and_marks_the_news_only_on_the_requests_of_the_person()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.ReadAll];
        reader.Rows =
        [
            new(Guid.CreateVersion7(), "SOP-1", HelpdeskRequestType.Problem, "Mío con novedades", CreatedAt, HelpdeskRequestState.Received,
                HelpdeskTicketStatus.InProgress, "Ana Pruebas", UserId, true),
            new(Guid.CreateVersion7(), "SOP-2", HelpdeskRequestType.Problem, "Ajeno con novedades", CreatedAt, HelpdeskRequestState.Received,
                HelpdeskTicketStatus.Done, "Bruno Pruebas", Guid.CreateVersion7(), true),
            new(Guid.CreateVersion7(), "SOP-3", HelpdeskRequestType.Problem, "Mío sin novedades", CreatedAt, HelpdeskRequestState.Failed,
                HelpdeskTicketStatus.Done, "Ana Pruebas", UserId, false),
        ];

        var result = await ListAsync(new ListHelpdeskRequestsRequest { Scope = "all" });

        Assert.Equal([("inProgress", true), ("resolved", false), ("failed", false)],
            result.Value.Items.Select(item => (item.State, item.HasNews)));
    }

    [Fact]
    public void A_row_without_news_has_no_has_news_in_the_json_and_one_with_news_has_it()
    {
        var without = System.Text.Json.JsonSerializer.Serialize(new HelpdeskRequestListItemResponse(Guid.CreateVersion7(), null, "problem", "T", CreatedAt, "sending", null),
            System.Text.Json.JsonSerializerOptions.Web);
        var with = System.Text.Json.JsonSerializer.Serialize(new HelpdeskRequestListItemResponse(Guid.CreateVersion7(), null, "problem", "T", CreatedAt, "sending", null, true),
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
    public async Task A_capture_opens_with_its_type_for_the_owner_and_for_readall_but_not_for_others_and_leaves_the_news()
    {
        var fileId = Guid.CreateVersion7();
        await files.WriteAsync("helpdesk/captura.png", new MemoryStream([1, 2, 3]), "image/png", Ct);
        reader.Capture = new HelpdeskCaptureFileRow(UserId, "helpdesk/captura.png", "image/png");

        var mine = await Service().OpenCaptureAsync(Guid.CreateVersion7(), fileId, Ct);
        reader.Capture = new HelpdeskCaptureFileRow(Guid.CreateVersion7(), "helpdesk/captura.png", "image/png");
        var foreign = await Service().OpenCaptureAsync(Guid.CreateVersion7(), fileId, Ct);
        permissions.Permissions[UserId] = [HelpdeskPermissions.ReadAll];
        var all = await Service().OpenCaptureAsync(Guid.CreateVersion7(), fileId, Ct);

        Assert.Equal("image/png", mine.Value.ContentType);
        Assert.Equal(new byte[] { 1, 2, 3 }, ((MemoryStream)mine.Value.Content).ToArray());
        Assert.Equal(HelpdeskRequestErrors.NotFound, foreign.Error);
        Assert.True(all.IsSuccess);
        Assert.Equal(0, unitOfWork.Transactions);
    }

    [Fact]
    public async Task A_capture_that_is_not_in_the_database_or_not_in_the_storage_is_not_found()
    {
        var absent = await Service().OpenCaptureAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), Ct);
        reader.Capture = new HelpdeskCaptureFileRow(UserId, "helpdesk/perdida.png", "image/png");
        var lost = await Service().OpenCaptureAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), Ct);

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
        reader.Detail = Detail(UserId, news: null) with { Video = new HelpdeskCaptureRow(videoId, "video/mp4") };
        var withVideo = (await Service().GetAsync(reader.Detail.Id, Ct)).Value;
        Assert.Equal(new HelpdeskCaptureResponse(videoId, "video/mp4"), withVideo.Video);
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
        new(RequestValidators.For(new ListHelpdeskRequestsRequestValidator()), new FakeCurrentUser { UserId = UserId }, permissions, reader,
            requests, files, unitOfWork, NullLogger<HelpdeskRequestQueryService>.Instance);

    private Task<Result<PagedResult<HelpdeskRequestListItemResponse>>> ListAsync(ListHelpdeskRequestsRequest request) =>
        Service().ListAsync(request, Ct);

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

        public Task<PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, CancellationToken cancellationToken)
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

        public Task<HelpdeskRequestDetailRow?> FindDetailAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(Detail is { } detail && detail.Id == requestId ? detail : null);

        public Task<HelpdeskCaptureFileRow?> FindCaptureAsync(Guid requestId, Guid fileId, CancellationToken cancellationToken) =>
            Task.FromResult(Capture);

        public Task<HelpdeskRequestSyncTargetRow?> FindSyncTargetAsync(Guid requestId, CancellationToken cancellationToken) =>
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
        public Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
