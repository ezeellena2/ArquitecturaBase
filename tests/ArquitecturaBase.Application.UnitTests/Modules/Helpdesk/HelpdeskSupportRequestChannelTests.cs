using System.Security.Cryptography;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskSupportRequestChannelTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 4, 5, 6];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Access_reflects_module_connection_account_activity_permission_and_storage_limits()
    {
        var disabled = await Fixture.CreateAsync(enabled: false);
        var disabledAccess = await disabled.Channel().FindAccessAsync(disabled.UserId, Ct);
        Assert.Equal(SupportRequestChannelAvailability.Disabled, disabledAccess.Availability);
        Assert.True(disabledAccess.IsInstalled);
        Assert.False(disabledAccess.IsEnabled);
        Assert.False(disabledAccess.CanRequest);

        var unpermitted = await Fixture.CreateAsync(hasPermission: false);
        var unpermittedAccess = await unpermitted.Channel().FindAccessAsync(unpermitted.UserId, Ct);
        Assert.Equal(SupportRequestChannelAvailability.Available, unpermittedAccess.Availability);
        Assert.False(unpermittedAccess.CanRequest);

        var inactive = await Fixture.CreateAsync(isActive: false);
        Assert.False((await inactive.Channel().FindAccessAsync(inactive.UserId, Ct)).CanRequest);

        var permitted = await Fixture.CreateAsync();
        var access = await permitted.Channel().FindAccessAsync(permitted.UserId, Ct);
        Assert.Equal(SupportRequestChannelAvailability.Available, access.Availability);
        Assert.True(access.CanRequest);
        Assert.Equal(HelpdeskAssistantCapabilitySource.ProposeRequestReference, access.ProposeCapability);
        Assert.Equal(
            new SupportRequestLimits(5, HelpdeskRequest.MaxAttachmentBytes, HelpdeskRequest.MaxTitleLength, HelpdeskRequest.MaxDescriptionLength),
            access.Limits);

        var noStorage = await Fixture.CreateAsync(storageAvailable: false);
        Assert.Equal(0, (await noStorage.Channel().FindAccessAsync(noStorage.UserId, Ct)).Limits.MaxCaptures);
    }

    [Fact]
    public async Task Creating_copies_verified_captures_saves_in_one_boundary_wakes_the_worker_and_answers_without_waiting_for_the_ticket()
    {
        // The channel answers its chat as soon as the request is saved: the ticket waits for the classification up to a minute,
        // and WhatsApp's inbound round answers its chats one at a time (AB-256).
        var fixture = await Fixture.CreateAsync();
        var pngDescriptor = await fixture.StageChannelCaptureAsync("whatsapp/inbound/1.bin", Png, "image/png");
        var jpgDescriptor = await fixture.StageChannelCaptureAsync("whatsapp/inbound/2.bin", Jpeg, "image/jpeg");
        var proposalId = Guid.NewGuid();
        var start = fixture.Time.GetUtcNow();

        var created = await fixture.CreateAsync(new SupportRequestCreationRequest(
            fixture.UserId,
            SupportRequestKind.Problem,
            "No guarda el filtro",
            "Al elegir dos fechas queda cargando.",
            HelpdeskRequestCodes.WhatsApp,
            [pngDescriptor, jpgDescriptor],
            proposalId));

        Assert.True(created.IsSuccess);
        Assert.Null(created.Value.TicketKey);
        Assert.Equal(TimeSpan.Zero, fixture.Time.GetUtcNow() - start);
        Assert.Equal((1, 1, CommitPolicy.OnSuccess), (fixture.UnitOfWork.Transactions, fixture.UnitOfWork.Commits, fixture.UnitOfWork.LastPolicy));
        Assert.Equal(["lock", "outbox", "commit"], fixture.Events);
        Assert.Equal([new HelpdeskDispatchesPending()], fixture.Outbox.Published);

        var saved = Assert.Single(fixture.Requests.Added);
        Assert.Equal(created.Value.RequestId, saved.Id);
        Assert.Equal((HelpdeskRequestOrigin.WhatsApp, proposalId, "", ""), (saved.Origin, saved.ProposalId, saved.ScreenName, saved.ScreenPath));
        Assert.Equal(2, fixture.StoredFiles.Files.Count);
        Assert.All(fixture.StoredFiles.Files, file =>
        {
            Assert.StartsWith("helpdesk/", file.StorageKey, StringComparison.Ordinal);
            Assert.Equal(fixture.UserId, file.OwnerUserId);
        });
    }

    [Fact]
    public async Task Repeated_proposal_returns_already_created_with_its_request_and_key_without_copying_or_counting()
    {
        var fixture = await Fixture.CreateAsync();
        var proposalId = Guid.NewGuid();
        var existingId = Guid.NewGuid();
        fixture.Requests.SeedExistingProposal(existingId, fixture.UserId, proposalId, "SOP-140");
        var pngDescriptor = await fixture.StageChannelCaptureAsync("whatsapp/inbound/repeat.png", Png, "image/png");
        var writesBefore = fixture.Store.WriteCount;

        var repeated = await fixture.Channel().CreateAsync(new SupportRequestCreationRequest(
            fixture.UserId, SupportRequestKind.Problem, "Repetido", "Texto válido",
            HelpdeskRequestCodes.WhatsApp, [pngDescriptor], proposalId), Ct);

        Assert.True(repeated.IsFailure);
        Assert.True(SupportRequestChannelErrors.TryGetAlreadyCreated(repeated.Error, out var foundId, out var ticketKey));
        Assert.Equal((existingId, "SOP-140"), (foundId, ticketKey));
        Assert.Equal(writesBefore, fixture.Store.WriteCount);
        Assert.Equal(0, fixture.UnitOfWork.Transactions);
    }

    [Fact]
    public async Task Unique_constraint_race_on_proposal_returns_already_created()
    {
        var fixture = await Fixture.CreateAsync();
        var proposalId = Guid.NewGuid();
        var winnerId = Guid.NewGuid();
        fixture.UnitOfWork.ThrowUniqueViolationOnCommit = () =>
        {
            fixture.Requests.RollbackProposal(proposalId);
            fixture.Requests.SeedExistingProposal(winnerId, fixture.UserId, proposalId, "SOP-141");
        };

        var raced = await fixture.Channel().CreateAsync(new SupportRequestCreationRequest(
            fixture.UserId, SupportRequestKind.Improvement, "Mejora concurrente", "Detalle válido",
            HelpdeskRequestCodes.WhatsApp, [], proposalId), Ct);

        Assert.True(raced.IsFailure);
        Assert.True(SupportRequestChannelErrors.TryGetAlreadyCreated(raced.Error, out var foundId, out var ticketKey));
        Assert.Equal((winnerId, "SOP-141"), (foundId, ticketKey));
    }

    [Fact]
    public async Task Hourly_limit_counts_both_app_and_channel_requests_and_reports_the_exact_wait()
    {
        var fixture = await Fixture.CreateAsync(requestsPerHour: 10);
        var now = fixture.Time.GetUtcNow().UtcDateTime;

        // 6 from app + 4 from WhatsApp within the last hour; oldest of the 10 was 58 minutes ago (2 minutes remaining).
        for (var i = 0; i < 6; i++)
        {
            fixture.Requests.SeedRecent(fixture.UserId, now.AddMinutes(-58 + i), HelpdeskRequestOrigin.App);
        }

        for (var i = 0; i < 4; i++)
        {
            fixture.Requests.SeedRecent(fixture.UserId, now.AddMinutes(-20 + i), HelpdeskRequestOrigin.WhatsApp);
        }

        var blocked = await fixture.Channel().CreateAsync(new SupportRequestCreationRequest(
            fixture.UserId, SupportRequestKind.Problem, "Décimo primero", "Detalle válido",
            HelpdeskRequestCodes.WhatsApp, [], Guid.NewGuid()), Ct);

        Assert.True(blocked.IsFailure);
        Assert.True(SupportRequestChannelErrors.TryGetRateLimit(blocked.Error, out var limit, out var retryAfterSeconds));
        Assert.Equal((10, 120), (limit, retryAfterSeconds));
        Assert.Empty(fixture.Requests.Added);

        // Advancing 2 minutes + 1 second lets the oldest request leave the 1-hour window.
        fixture.Time.Advance(TimeSpan.FromSeconds(121));
        var allowed = await fixture.CreateAsync(new SupportRequestCreationRequest(
            fixture.UserId, SupportRequestKind.Problem, "Ahora entra", "Detalle válido",
            HelpdeskRequestCodes.WhatsApp, [], Guid.NewGuid()));
        Assert.True(allowed.IsSuccess);
    }

    [Fact]
    public async Task Disabled_module_unpermitted_account_and_invalid_captures_or_fields_fail_cleanly_without_saving()
    {
        var disabled = await Fixture.CreateAsync(enabled: false);
        var offResult = await disabled.Channel().CreateAsync(ValidRequest(disabled.UserId), Ct);
        Assert.Equal(SupportRequestChannelErrors.NotInstalled, offResult.Error);

        var forbidden = await Fixture.CreateAsync(hasPermission: false);
        var forbiddenResult = await forbidden.Channel().CreateAsync(ValidRequest(forbidden.UserId), Ct);
        Assert.Equal(SupportRequestChannelErrors.Forbidden, forbiddenResult.Error);

        var fixture = await Fixture.CreateAsync();
        var badOrigin = await fixture.Channel().CreateAsync(ValidRequest(fixture.UserId) with { ChannelOrigin = "email" }, Ct);
        Assert.Equal(SupportRequestChannelErrors.Invalid, badOrigin.Error);

        var badTitle = await fixture.Channel().CreateAsync(ValidRequest(fixture.UserId) with { Title = "Con\nsalto" }, Ct);
        Assert.Equal(SupportRequestChannelErrors.Invalid, badTitle.Error);

        var notImage = await fixture.StageChannelCaptureAsync("whatsapp/inbound/text.bin", "hola"u8.ToArray(), "image/png");
        var badBytes = await fixture.Channel().CreateAsync(ValidRequest(fixture.UserId) with { Captures = [notImage] }, Ct);
        Assert.Equal(SupportRequestChannelErrors.Invalid, badBytes.Error);

        var goodImage = await fixture.StageChannelCaptureAsync("whatsapp/inbound/ok.png", Png, "image/png");
        var tamperedHash = goodImage with { Sha256 = new string('0', 64) };
        var badHash = await fixture.Channel().CreateAsync(ValidRequest(fixture.UserId) with { Captures = [tamperedHash] }, Ct);
        Assert.Equal(SupportRequestChannelErrors.Invalid, badHash.Error);

        Assert.Empty(fixture.Requests.Added);
        Assert.Equal(0, fixture.Outbox.Notices);
    }

    [Fact]
    public void Detail_response_serializes_origin_only_when_created_from_whatsapp()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var appDetail = new HelpdeskRequestDetailResponse(
            Guid.NewGuid(), "SOP-1", "problem", "Título", new DateTime(2026, 12, 3, 14, 0, 0, DateTimeKind.Utc), "received", "Ana", true, "Desc", [], []);
        var whatsAppDetail = appDetail with { Origin = HelpdeskRequestCodes.WhatsApp };

        using var appJson = JsonDocument.Parse(JsonSerializer.Serialize(appDetail, options));
        Assert.False(appJson.RootElement.TryGetProperty("origin", out _));

        using var whatsAppJson = JsonDocument.Parse(JsonSerializer.Serialize(whatsAppDetail, options));
        Assert.Equal("whatsapp", whatsAppJson.RootElement.GetProperty("origin").GetString());
    }

    private static SupportRequestCreationRequest ValidRequest(Guid userId) => new(
        userId,
        SupportRequestKind.Problem,
        "Falla al abrir",
        "Queda la pantalla en blanco.",
        HelpdeskRequestCodes.WhatsApp,
        [],
        Guid.NewGuid());

    private sealed class Fixture
    {
        public Guid UserId { get; private set; }
        public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 12, 3, 14, 0, 0, TimeSpan.Zero));
        public List<string> Events { get; } = [];
        public MemoryPrivateFileStore Store { get; private init; } = null!;
        public FakeStoredFiles StoredFiles { get; } = new();
        public InMemoryUserAccounts Accounts { get; } = new();
        public FakePermissions Permissions { get; } = new();
        public ChannelFakeRequests Requests { get; private set; } = null!;
        public ChannelFakeUnitOfWork UnitOfWork { get; private set; } = null!;
        public RecordingOutbox Outbox { get; private set; } = null!;
        public HelpdeskOptions Options { get; private init; } = null!;

        public static async Task<Fixture> CreateAsync(
            bool enabled = true,
            bool hasPermission = true,
            bool isActive = true,
            bool storageAvailable = true,
            int requestsPerHour = 10)
        {
            var full = new Fixture
            {
                Store = new MemoryPrivateFileStore(storageAvailable),
                Options = new HelpdeskOptions
                {
                    Jira = new HelpdeskJiraOptions { BaseUrl = enabled ? "https://soporte.example.atlassian.net" : null },
                    CustomerLabel = "cliente-pruebas",
                    RequestsPerHour = requestsPerHour,
                },
            };
            full.Requests = new ChannelFakeRequests(full.Time, full.Events);
            full.UnitOfWork = new ChannelFakeUnitOfWork(full.Events);
            full.Outbox = new RecordingOutbox(full.UnitOfWork, full.Events);
            var user = full.Accounts.AddUser("ana@example.com", isActive: isActive, phoneNumber: "+5491123456789");
            await full.Accounts.ArrangeAsync(accounts => accounts.SetDisplayNameAsync(user.Id, "Ana Gómez", Ct));
            full.UserId = user.Id;
            if (hasPermission) full.Permissions.Grant(full.UserId, HelpdeskPermissions.Request);
            return full;
        }

        public HelpdeskSupportRequestChannel Channel()
        {
            var recorder = new HelpdeskChannelRequestRecorder(
                Accounts, Permissions, Store, StoredFiles, Requests, Requests, new FixedVersion(), Time);
            var service = new HelpdeskChannelRequestService(
                Microsoft.Extensions.Options.Options.Create(Options),
                recorder,
                Requests,
                Outbox,
                UnitOfWork,
                NullLogger<HelpdeskChannelRequestService>.Instance);
            return new HelpdeskSupportRequestChannel(service);
        }

        public async Task<SupportRequestCaptureDescriptor> StageChannelCaptureAsync(string key, byte[] bytes, string contentType)
        {
            await using var stream = new MemoryStream(bytes, writable: false);
            await Store.WriteOnceAsync(key, stream, contentType, Ct);
            return new SupportRequestCaptureDescriptor(key, contentType, bytes.LongLength, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        }

        public async Task<Result<SupportRequestCreatedResponse>> CreateAsync(SupportRequestCreationRequest request)
        {
            var pending = Channel().CreateAsync(request, Ct);
            for (var step = 0; step < 100 && !pending.IsCompleted; step++)
            {
                Time.Advance(HelpdeskRequestService.PollInterval);
                await Task.Yield();
            }

            Assert.True(pending.IsCompleted, "Channel creation did not finish on the fake clock.");
            return await pending;
        }
    }

    private sealed class FakeStoredFiles : IStoredFileRepository
    {
        public List<ArquitecturaBase.Domain.Files.StoredFile> Files { get; } = [];
        public void Add(ArquitecturaBase.Domain.Files.StoredFile file) => Files.Add(file);
        public void RemoveRange(IEnumerable<ArquitecturaBase.Domain.Files.StoredFile> files) => throw new NotSupportedException();
    }

    private sealed class FakePermissions : ArquitecturaBase.Application.Interfaces.Integrations.Identity.IPermissionService
    {
        private readonly HashSet<(Guid UserId, string Permission)> granted = [];
        public void Grant(Guid userId, string permission) => granted.Add((userId, permission));
        public Task<bool> HasPermissionAsync(Guid userId, string permission, CancellationToken cancellationToken) =>
            Task.FromResult(granted.Contains((userId, permission)));
        public Task<IReadOnlyCollection<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyCollection<string>>(granted.Where(g => g.UserId == userId).Select(g => g.Permission).ToArray());
        public Task InvalidateUserPermissionsAsync(Guid userId, CancellationToken cancellationToken)
        {
            _ = granted.Count;
            return Task.CompletedTask;
        }

        public Task InvalidateAllPermissionsAsync(CancellationToken cancellationToken)
        {
            _ = granted.Count;
            return Task.CompletedTask;
        }
    }

    private sealed class ChannelFakeUnitOfWork(List<string> events) : IUnitOfWork
    {
        public int Transactions { get; private set; }
        public int Commits { get; private set; }
        public CommitPolicy LastPolicy { get; private set; }
        public bool InTransaction { get; private set; }
        public Action? ThrowUniqueViolationOnCommit { get; set; }

        public async Task<TResult> ExecuteInTransactionAsync<TResult>(
            Func<CancellationToken, Task<TResult>> work, CommitPolicy commitPolicy, CancellationToken cancellationToken)
            where TResult : Result
        {
            Transactions++;
            LastPolicy = commitPolicy;
            InTransaction = true;
            try
            {
                var result = await work(cancellationToken);
                if (ThrowUniqueViolationOnCommit is { } onConflict)
                {
                    ThrowUniqueViolationOnCommit = null;
                    onConflict();
                    throw new UniqueConstraintViolationException("IX_HelpdeskRequests_ProposalId", new InvalidOperationException("duplicate key"));
                }

                if (commitPolicy == CommitPolicy.OnAnyResult || result is not Result { IsFailure: true })
                {
                    Commits++;
                    events.Add("commit");
                }

                return result;
            }
            finally
            {
                InTransaction = false;
            }
        }
    }

    private sealed class ChannelFakeRequests(TimeProvider time, List<string> events) : IHelpdeskRequestRepository, IHelpdeskRequestReader
    {
        private readonly List<(Guid Id, Guid RequesterUserId, Guid ProposalId, string? TicketKey)> proposals = [];
        private readonly List<(Guid RequesterUserId, DateTime CreatedAtUtc, HelpdeskRequestOrigin Origin)> recent = [];
        private DateTime createdAt;

        public List<HelpdeskRequest> Added { get; } = [];
        public int Reads { get; private set; }
        public int? TicketOnRead { get; set; }
        public int? ReceivedOnRead { get; set; }

        public void SeedExistingProposal(Guid id, Guid requesterUserId, Guid proposalId, string? ticketKey) =>
            proposals.Add((id, requesterUserId, proposalId, ticketKey));

        public void RollbackProposal(Guid proposalId)
        {
            Added.RemoveAll(r => r.ProposalId == proposalId);
            proposals.RemoveAll(p => p.ProposalId == proposalId);
        }

        public void SeedRecent(Guid requesterUserId, DateTime createdAtUtc, HelpdeskRequestOrigin origin) =>
            recent.Add((requesterUserId, createdAtUtc, origin));

        public void Add(HelpdeskRequest request)
        {
            Added.Add(request);
            recent.Add((request.RequesterUserId!.Value, time.GetUtcNow().UtcDateTime, request.Origin));
            if (request.ProposalId is { } proposalId) proposals.Add((request.Id, request.RequesterUserId!.Value, proposalId, request.TicketKey));
        }

        public Task LockRequesterAsync(Guid requesterUserId, CancellationToken cancellationToken)
        {
            events.Add("lock");
            return Task.CompletedTask;
        }

        public Task<HelpdeskProposalRequestRow?> FindByProposalIdAsync(Guid proposalId, CancellationToken cancellationToken)
        {
            var match = proposals.SingleOrDefault(p => p.ProposalId == proposalId);
            return Task.FromResult(match.Id == Guid.Empty ? null : new HelpdeskProposalRequestRow(match.Id, match.RequesterUserId, match.TicketKey));
        }

        public Task<IReadOnlyList<DateTime>> ListRecentCreationTimesAsync(Guid requesterUserId, DateTime sinceExclusiveUtc, int limit, CancellationToken cancellationToken)
        {
            IReadOnlyList<DateTime> times = [.. recent
                .Where(r => r.RequesterUserId == requesterUserId && r.CreatedAtUtc > sinceExclusiveUtc)
                .OrderByDescending(r => r.CreatedAtUtc)
                .Select(r => r.CreatedAtUtc)
                .Take(limit)];
            return Task.FromResult(times);
        }

        public Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken)
        {
            Reads++;
            var request = Added.SingleOrDefault(candidate => candidate.Id == requestId);
            if (request is null) return Task.FromResult<HelpdeskRequestResponse?>(null);
            var keyed = Reads >= TicketOnRead;
            var received = Reads >= (ReceivedOnRead ?? TicketOnRead);
            return Task.FromResult<HelpdeskRequestResponse?>(new(request.Id, keyed ? "SOP-132" : null,
                HelpdeskRequestCodes.Of(request.Type), request.Title,
                createdAt == default ? createdAt = time.GetUtcNow().UtcDateTime : createdAt,
                received ? "received" : HelpdeskRequestCodes.Of(request.State)));
        }

        public Task<HelpdeskRequest?> GetAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetForDispatchAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListForSyncAsync(IReadOnlyCollection<string> ticketKeys, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveAsync(HelpdeskRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsOtherRetentionRunAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequest?> GetSystemByFingerprintAsync(string fingerprint, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task LockSystemFailureAsync(string fingerprint, DateTime dayUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountSystemCreatedSinceAsync(DateTime sinceUtc, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskRequest>> ListExpiredClosedAsync(DateTime retentionCutoffUtc, DateTime confirmationCutoffUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RemoveRangeAsync(IReadOnlyCollection<HelpdeskRequest> requests, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> ListDueReplyIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsFailedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskAttachmentFileRow>> ListAttachmentFilesAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskVideoFileRow?> FindVideoFileAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequestDetailRow?> FindDetailAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskCaptureFileRow?> FindCaptureAsync(Guid requestId, Guid fileId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequestSyncTargetRow?> FindSyncTargetAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskSimilarRequestRow>> ListSimilarAsync(IReadOnlyList<string> terms, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class RecordingOutbox(ChannelFakeUnitOfWork unitOfWork, List<string> events) : IMessageOutbox
    {
        public List<object> Published { get; } = [];
        public int Notices => Published.Count;

        public void Publish<TMessage>(TMessage message)
            where TMessage : class
        {
            if (!unitOfWork.InTransaction) throw new InvalidOperationException("A message is published inside a unit of work (ADR 0039).");
            Published.Add(message);
            events.Add("outbox");
        }

        public void Schedule<TMessage>(TMessage message, DateTimeOffset at)
            where TMessage : class => throw new NotSupportedException();
    }

    private sealed class FixedVersion : IHelpdeskAppVersion
    {
        public string Version => "abc1234";
    }
}
