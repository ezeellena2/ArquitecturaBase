using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// El alta: sube las capturas antes del límite, guarda el pedido y sus archivos en uno solo, despierta al worker después del
/// commit y lee la fila hasta 5 segundos. Si el pedido queda «Recibido», responde con su clave; si no, «Enviando», con la
/// clave si ya la tiene: la clave sola no corta la espera.
/// </summary>
public sealed class HelpdeskRequestServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task When_the_ticket_key_appears_during_the_wait_it_answers_received_with_its_number()
    {
        var fixture = await Fixture.CreateAsync();
        fixture.Requests.TicketOnRead = 3;
        var start = fixture.Time.GetUtcNow();

        var result = await fixture.CreateAsync(CreateHelpdeskRequestRequestValidatorTests.Request());

        Assert.True(result.IsSuccess);
        Assert.Equal(("SOP-132", "received"), (result.Value.TicketKey, result.Value.State));
        Assert.Equal(3, fixture.Requests.Reads);
        Assert.Equal(HelpdeskRequestService.PollInterval * 2, fixture.Time.GetUtcNow() - start);
    }

    [Fact]
    public async Task A_ticket_key_that_is_still_sending_its_screenshots_keeps_the_wait_until_it_is_received()
    {
        var fixture = await Fixture.CreateAsync();
        fixture.Requests.TicketOnRead = 2;
        fixture.Requests.ReceivedOnRead = 4;
        var start = fixture.Time.GetUtcNow();

        var result = await fixture.CreateAsync(CreateHelpdeskRequestRequestValidatorTests.Request());

        Assert.True(result.IsSuccess);
        Assert.Equal(("SOP-132", "received"), (result.Value.TicketKey, result.Value.State));
        Assert.Equal(4, fixture.Requests.Reads);
        Assert.Equal(HelpdeskRequestService.PollInterval * 3, fixture.Time.GetUtcNow() - start);
    }

    [Fact]
    public async Task When_the_ticket_key_appears_but_the_request_is_not_received_in_five_seconds_it_answers_sending_with_the_key()
    {
        var fixture = await Fixture.CreateAsync();
        fixture.Requests.TicketOnRead = 2;
        fixture.Requests.ReceivedOnRead = 100;
        var start = fixture.Time.GetUtcNow();

        var result = await fixture.CreateAsync(CreateHelpdeskRequestRequestValidatorTests.Request());

        Assert.True(result.IsSuccess);
        Assert.Equal(HelpdeskRequestService.CreationWait, fixture.Time.GetUtcNow() - start);
        Assert.Equal(("SOP-132", "sending"), (result.Value.TicketKey, result.Value.State));
    }

    [Fact]
    public async Task When_the_ticket_key_does_not_appear_in_five_seconds_it_answers_sending()
    {
        var fixture = await Fixture.CreateAsync();
        var start = fixture.Time.GetUtcNow();

        var result = await fixture.CreateAsync(CreateHelpdeskRequestRequestValidatorTests.Request());

        Assert.True(result.IsSuccess);
        Assert.Equal(TimeSpan.FromSeconds(5), HelpdeskRequestService.CreationWait);
        Assert.Equal(HelpdeskRequestService.CreationWait, fixture.Time.GetUtcNow() - start);
        Assert.Equal((null, "sending", "problem"), (result.Value.TicketKey, result.Value.State, result.Value.Type));
        Assert.Equal(("No guarda el formulario", start.UtcDateTime), (result.Value.Title, result.Value.CreatedAtUtc));
    }

    [Fact]
    public async Task It_saves_the_request_and_its_screenshots_in_one_boundary_and_then_wakes_the_worker()
    {
        var fixture = await Fixture.CreateAsync();
        fixture.UnitOfWork = new FakeUnitOfWork(fixture.Events) { OnCommit = () => fixture.Events.Add($"files:{fixture.Store.WriteCount}") };
        var request = CreateHelpdeskRequestRequestValidatorTests.Request() with
        {
            Type = "improvement",
            Captures = [CreateHelpdeskRequestRequestValidatorTests.Png, CreateHelpdeskRequestRequestValidatorTests.Jpeg],
        };

        var result = await fixture.CreateAsync(request);

        Assert.True(result.IsSuccess);
        Assert.Equal((1, 1, CommitPolicy.OnSuccess), (fixture.UnitOfWork.Transactions, fixture.UnitOfWork.Commits, fixture.UnitOfWork.LastPolicy));
        Assert.Equal(["commit", "files:2", "notify"], fixture.Events);

        var saved = Assert.Single(fixture.Requests.Added);
        Assert.Equal(result.Value.Id, saved.Id);
        Assert.Equal(
            (HelpdeskRequestType.Improvement, fixture.UserId, "Ana Pruebas", "ana@example.com", "abc1234", "/forms/123"),
            (saved.Type, saved.RequesterUserId, saved.RequesterName, saved.RequesterEmail, saved.AppVersion, saved.ScreenPath));
        Assert.Equal(
            fixture.StoredFiles.Files.Select(file => file.Id),
            saved.Attachments.OrderBy(attachment => attachment.Position).Select(attachment => attachment.StoredFileId));
        Assert.Equal(["image/png", "image/jpeg"], fixture.StoredFiles.Files.Select(file => file.ContentType));
        Assert.All(fixture.StoredFiles.Files, file => Assert.Equal(fixture.UserId, file.OwnerUserId));
        foreach (var file in fixture.StoredFiles.Files) Assert.NotNull(await fixture.Store.OpenReadAsync(file.StorageKey, Ct));
    }

    [Fact]
    public async Task An_invalid_request_uploads_nothing_saves_nothing_and_wakes_nobody()
    {
        var fixture = await Fixture.CreateAsync();
        var request = CreateHelpdeskRequestRequestValidatorTests.Request() with
        {
            Title = null,
            Captures = [CreateHelpdeskRequestRequestValidatorTests.Png],
        };

        var result = await fixture.CreateAsync(request);

        Assert.IsType<ValidationError>(result.Error);
        Assert.Equal((0, 0, 0), (fixture.Store.WriteCount, fixture.UnitOfWork.Transactions, fixture.Signal.Notices));
    }

    [Fact]
    public async Task Without_private_storage_the_limit_is_zero_screenshots_and_one_is_rejected_on_files()
    {
        var fixture = await Fixture.CreateAsync(new MemoryPrivateFileStore(available: false));
        var withScreenshot = CreateHelpdeskRequestRequestValidatorTests.Request() with { Captures = [CreateHelpdeskRequestRequestValidatorTests.Png] };

        var rejected = await fixture.CreateAsync(withScreenshot);
        var withoutScreenshots = await fixture.CreateAsync(CreateHelpdeskRequestRequestValidatorTests.Request());

        var error = Assert.IsType<ValidationError>(rejected.Error);
        Assert.Equal(HelpdeskRequestErrors.AttachmentsUnavailable.Code, error.Code);
        Assert.Equal(["files"], error.Errors.Keys);
        Assert.True(withoutScreenshots.IsSuccess);
        Assert.Equal((0, 1), (fixture.Store.WriteCount, fixture.UnitOfWork.Transactions));
    }

    [Fact]
    public async Task The_limits_follow_the_entity_the_settings_the_private_storage_and_the_version()
    {
        var defaults = await Fixture.LimitsAsync(new MemoryPrivateFileStore());
        var configured = await Fixture.LimitsAsync(new MemoryPrivateFileStore(), new HelpdeskSettingsResponse(40, 8, 120, 3));
        var off = await Fixture.LimitsAsync(new MemoryPrivateFileStore(available: false), new HelpdeskSettingsResponse(40, 8, 120, 3));

        Assert.Equal((5, 5L * 1024 * 1024, 100L * 1024 * 1024, 300, 120, 4000, "abc1234"),
            (defaults.MaxCaptures, defaults.MaxCaptureBytes, defaults.MaxVideoBytes, defaults.MaxRecordingSeconds,
                defaults.MaxTitleLength, defaults.MaxDescriptionLength, defaults.Version));
        Assert.Equal(["image/png", "image/jpeg"], defaults.AcceptedTypes);
        Assert.Equal(["video/mp4", "video/quicktime", "video/webm"], defaults.VideoTypes);

        Assert.Equal((40L * 1024 * 1024, 480), (configured.MaxVideoBytes, configured.MaxRecordingSeconds));
        Assert.Equal((0, 0L, 480), (off.MaxCaptures, off.MaxVideoBytes, off.MaxRecordingSeconds));
    }

    private sealed class Fixture
    {
        public List<string> Events { get; } = [];
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero));
        public MemoryPrivateFileStore Store { get; private init; } = new();
        public MemoryStoredFileRepository StoredFiles { get; } = new();
        public InMemoryUserAccounts Accounts { get; } = new();
        public FakeRequests Requests { get; private set; } = null!;
        public RecordingSignal Signal { get; private set; } = null!;
        public FakeUnitOfWork UnitOfWork { get; set; } = null!;
        public Guid UserId { get; private set; }

        public static async Task<Fixture> CreateAsync(MemoryPrivateFileStore? store = null)
        {
            var fixture = new Fixture { Store = store ?? new MemoryPrivateFileStore() };
            fixture.UnitOfWork = new FakeUnitOfWork(fixture.Events);
            fixture.Requests = new FakeRequests(fixture.Time);
            fixture.Signal = new RecordingSignal(fixture.Events);
            var user = fixture.Accounts.AddUser("ana@example.com");
            await fixture.Accounts.ArrangeAsync(accounts => accounts.SetDisplayNameAsync(user.Id, "Ana Pruebas", Ct));
            fixture.UserId = user.Id;
            return fixture;
        }

        public static async Task<HelpdeskLimitsResponse> LimitsAsync(MemoryPrivateFileStore store, HelpdeskSettingsResponse? settings = null) =>
            (await new Fixture().Service(store, settings).GetLimitsAsync(Ct)).Value;

        // The wait reads the row on the fake clock: the test moves it until the answer arrives.
        public async Task<Result<HelpdeskRequestResponse>> CreateAsync(CreateHelpdeskRequestRequest request)
        {
            var pending = Service(Store).CreateAsync(request, Ct);
            for (var step = 0; step < 100 && !pending.IsCompleted; step++)
            {
                Time.Advance(HelpdeskRequestService.PollInterval);
                await Task.Yield();
            }

            Assert.True(pending.IsCompleted, "The creation did not finish on the fake clock.");
            return await pending;
        }

        private HelpdeskRequestService Service(MemoryPrivateFileStore store, HelpdeskSettingsResponse? settings = null) => new(
            RequestValidators.For(new CreateHelpdeskRequestRequestValidator()),
            new FakeCurrentUser { UserId = UserId },
            new HelpdeskRequestRecorder(Accounts, store, StoredFiles, Requests, new FakeSettings(settings), new FixedVersion(), Time),
            Requests,
            Signal,
            UnitOfWork,
            Time,
            NullLogger<HelpdeskRequestService>.Instance);
    }

    private sealed class FakeSettings(HelpdeskSettingsResponse? response) : IHelpdeskSettingsReader
    {
        public Task<HelpdeskSettingsResponse> FindAsync(CancellationToken cancellationToken) =>
            Task.FromResult(response ?? HelpdeskSettingsResponse.From(HelpdeskSettings.Create()));
    }

    private sealed class FakeRequests(TimeProvider time) : IHelpdeskRequestRepository, IHelpdeskRequestReader
    {
        public List<HelpdeskRequest> Added { get; } = [];
        public int Reads { get; private set; }

        /// <summary>En qué lectura aparece la clave del ticket, como si el worker la hubiera guardado; null, nunca.</summary>
        public int? TicketOnRead { get; set; }

        /// <summary>
        /// En qué lectura queda «Recibido», con sus capturas en Jira; null, junto con la clave. Antes, la fila tiene la clave y
        /// sigue «Enviando», como entre los dos commits del worker.
        /// </summary>
        public int? ReceivedOnRead { get; set; }

        public void Add(HelpdeskRequest request) => Added.Add(request);

        public Task<PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The creation does not list.");

        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(Added.SingleOrDefault(request => request.Id == requestId));

        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The creation does not dispatch.");

        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The creation does not apply queries.");

        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The creation does not dispatch.");

        public Task<IReadOnlyList<Guid>> ListDueReplyIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The doubles do not list replies.");

        public Task<bool> ExistsFailedAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("The creation does not check the health.");

        public Task<HelpdeskRequestDetailRow?> FindDetailAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The creation does not read the detail.");

        public Task<HelpdeskCaptureFileRow?> FindCaptureAsync(Guid requestId, Guid fileId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The creation does not read the detail.");

        public Task<IReadOnlyList<HelpdeskAttachmentFileRow>> ListAttachmentFilesAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The creation does not dispatch.");

        public Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken)
        {
            Reads++;
            var request = Added.SingleOrDefault(candidate => candidate.Id == requestId);
            if (request is null) return Task.FromResult<HelpdeskRequestResponse?>(null);
            var keyed = Reads >= TicketOnRead;
            var received = Reads >= (ReceivedOnRead ?? TicketOnRead);
            return Task.FromResult<HelpdeskRequestResponse?>(new(request.Id, keyed ? "SOP-132" : null,
                HelpdeskRequestCodes.Of(request.Type), request.Title, CreatedAt(),
                received ? "received" : HelpdeskRequestCodes.Of(request.State)));
        }

        private DateTime createdAt;

        // The interceptor stamps CreatedAtUtc on save; the fake keeps the time of the first read, right after the commit.
        private DateTime CreatedAt() => createdAt == default ? createdAt = time.GetUtcNow().UtcDateTime : createdAt;
    }

    private sealed class RecordingSignal(List<string> events) : IHelpdeskDispatchSignal
    {
        public int Notices { get; private set; }

        public void Notify()
        {
            Notices++;
            events.Add("notify");
        }
    }

    private sealed class FixedVersion : IHelpdeskAppVersion
    {
        public string Version => "abc1234";
    }
}
