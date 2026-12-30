using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Channels;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;

internal sealed class AssistantOperationsFixture
{
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 10, 17, 12, 0, 0, TimeSpan.Zero));
    /// <summary>The business's time zone, Buenos Aires by default: the day of the quotas (RC5).</summary>
    public FakeSystemSettingsReader Settings { get; } = new();
    public InMemoryUserAccounts Users { get; } = new();
    public FakePermissionService Permissions { get; } = new();
    public FakeUnitOfWork Work { get; } = new();
    public OperationsStore Store { get; }
    public OperationsProtector Protector { get; } = new();
    public RoundtripAssistantSource Source { get; } = new();
    public AiAssistantModelProfile[] Profiles { get; }
    public AiAssistantAudioModelProfile[] AudioProfiles { get; }
    public AiAssistantDocumentModelProfile[] DocumentProfiles { get; }
    public AiAssistantLimits Limits { get; }
    public AssistantChannelContext Context { get; }
    public Guid ActorId => Context.ActorUserId;
    public Guid SubjectId => Context.SubjectUserId!.Value;
    public AiAssistantOperations Service { get; }
    // I4: what reads the seal and the catalog, for a dispatch or a lookup built over the same store.
    public AiAssistantCapabilityCatalogPolicy Catalog { get; }
    public AiAssistantAccessGuard Guard { get; }
    public AiAssistantResponsePolicy Responses { get; }
    // I8, review: what the response policy logs about content that cannot be read, only ids.
    public FakeLogger<AiAssistantResponsePolicy> ResponseLog { get; } = new();
    // I7, review: the saved key's probes, one per request and after the checks in memory.
    public FictionalCredentials.Protector Secrets { get; } = new();
    public FictionalCredentials.KeyRing KeyRing { get; } = new();

    // extraCapabilities: other definitions the catalog registers next to Source, such as two versions of one Id (I4).
    public AssistantOperationsFixture(bool qualified = true, bool audioQualified = false, bool documentQualified = false, AiAssistantLimits? limits = null,
        IReadOnlyList<AssistantCapabilityDefinition>? extraCapabilities = null)
    {
        var actor = Users.AddUser("operator-operations@example.test");
        var subject = Users.AddUser("subject-operations@example.test");
        Permissions.Permissions[actor.Id] = ["fictional.channel.read", "fictional.channel.send"];
        Permissions.Permissions[subject.Id] = ["formrecords.create"];
        Context = new("fixture-operations", actor.Id, subject.Id, "en", "UTC",
            new(["fictional.channel.read", "fictional.channel.send"], []), [new("fixture.proposal", 1)], [new("assistant_proposal", 1)]);
        Store = new(Clock, Work);
        Limits = limits ??= new AiAssistantLimits();
        Profiles = qualified ? [new AiAssistantModelProfile(AiProvider.OpenAI, "model", limits.ContextBytes, true, true) { Id = "fixture-profile", Version = 3 }] : [];
        AudioProfiles = audioQualified ? [new(AiProvider.OpenAI, "audio-model", "fixture-audio", 2, ["audio/ogg"], 25000000)] : [];
        DocumentProfiles = documentQualified
            ? [new(AiProvider.OpenAI, "vision-model", "fixture-document", 4, ["application/pdf", "image/jpeg", "image/png"], 10 * 1024 * 1024, 10)] : [];
        var catalog = Catalog = new AiAssistantCapabilityCatalogPolicy(
            extraCapabilities is null ? [Source] : [Source, new PreparedAssistantCapabilitySource(extraCapabilities)], Permissions);
        var guard = Guard = new AiAssistantAccessGuard(Users, Permissions, new AiAssistantTextProfilePolicy(Profiles, limits, NoConnectionChecks.Instance), new FakeCurrentUser { UserId = Guid.NewGuid() }, catalog,
            new(AudioProfiles, DocumentProfiles, new MemoryPrivateFileStore()), new AiConnectionCandidatePolicy(Secrets, KeyRing));
        var responses = Responses = new AiAssistantResponsePolicy(Protector, Clock, catalog, ResponseLog);
        var submissions = AssistantEngine.Submissions(Store, new AiAssistantAdmissionPolicy(Store, Store, limits, Settings), Store, guard, Protector,
            new OperationsFingerprint(), limits, responses);
        Service = new(Store, guard, submissions, Work, Store, responses, NullLogger<AiAssistantOperations>.Instance);
    }

    // I14: a person's quota of a channel spent that day, with receipts whose turns did not expire.
    public void SpendQuota(Guid actorId, string channelId, DateTime acceptedAtUtc, int count, bool isAudio = false, bool isDocument = false)
    {
        for (var index = 0; index < count; index++)
            Store.Receipts.Add(AiAssistantRequestReceipt.Create(actorId, Guid.NewGuid(), "fixture-fingerprint", "test", Guid.NewGuid(), Guid.NewGuid(),
                acceptedAtUtc, acceptedAtUtc.AddDays(30), channelId, isAudio, isDocument));
    }

    // I14: the installation's pending turns up to its capacity, of another person.
    public void FillCapacity(DateTime submittedAtUtc)
    {
        for (var index = 0; index < Limits.PendingCapacity; index++)
        {
            var conversation = AiConversation.Create(SubjectId, submittedAtUtc);
            Store.Conversations.Add(conversation);
            Store.Turns.Add(AiAssistantTurn.Create(SubjectId, conversation.Id, Guid.NewGuid(), 1, "", "en", "UTC", AiProvider.OpenAI, "model", 1,
                submittedAtUtc, submittedAtUtc.AddHours(1)));
        }
    }

    public AssistantOperationRequest Request(Guid? requestId = null) => new(requestId ?? Guid.NewGuid(), Context,
        "Fictitious visit requiring a form", Clock.GetUtcNow().UtcDateTime.AddMinutes(-2), Clock.GetUtcNow().UtcDateTime.AddHours(2));

    public (AiAssistantTurn Turn, AssistantObservedProposal Proposal, DateTime OccurredAtUtc) SeedCompleted()
    {
        var (turn, proposals, occurredAtUtc) = Seed(1);
        return (turn, proposals[0], occurredAtUtc);
    }

    // Casos del asistente: a turn closed with assistant_proposal@2 on several proposals, stored with their ordinals in order.
    public (AiAssistantTurn Turn, IReadOnlyList<AssistantObservedProposal> Proposals) SeedCompletedWithProposals(int count)
    {
        var (turn, proposals, _) = Seed(count);
        return (turn, proposals);
    }

    private (AiAssistantTurn Turn, IReadOnlyList<AssistantObservedProposal> Proposals, DateTime OccurredAtUtc) Seed(int count)
    {
        var now = Clock.GetUtcNow().UtcDateTime;
        var occurredAtUtc = now.AddMinutes(-10);
        var capturedContext = Context with { RequiredPermissions = new(Context.RequiredPermissions.Actor, ["formrecords.create"]) };
        var profile = new AiAssistantExecutionProfileSnapshot("fixture-profile", 3, "capabilities-v1", 1, capturedContext);
        var profileJson = JsonSerializer.SerializeToNode(profile, AiAssistantResponsePolicy.JsonOptions)!;
        profileJson["occurredAtUtc"] = JsonValue.Create(occurredAtUtc);
        var conversation = AiConversation.Create(ActorId, now, Context.ChannelId);
        var turn = AiAssistantTurn.Create(ActorId, conversation.Id, Guid.NewGuid(), 1, "", Context.Culture, Context.TimeZoneId,
            AiProvider.OpenAI, "model", 1, now, now.AddHours(2), Context.ChannelId);
        if (turn.SealExecutionProfile(profileJson.ToJsonString(AiAssistantResponsePolicy.JsonOptions)).IsFailure)
            throw new InvalidOperationException("The operation fixture profile must seal before claiming.");
        turn.ProtectQuestion(Protector.Protect(ActorId, conversation.Id, turn.Id, "question", turn.PayloadRevision, "Fictional private input"));
        if (turn.Claim(Guid.NewGuid(), now.AddSeconds(90)).IsFailure) throw new InvalidOperationException("The operation fixture must claim.");
        var proposals = Enumerable.Range(1, count).Select(_ => new AssistantObservedProposal(turn.Id, Guid.NewGuid(), new("fixture.proposal", 1),
            new RoundtripAssistantPayload(Source.ResourceId, Source.PrivateText), AssistantCapabilityRole.None)).ToArray();
        var outputs = proposals.Select(proposal => JsonSerializer.Serialize(new { output = new { state = "proposed", proposalId = proposal.Id,
            payload = new { resourceId = Source.ResourceId, privateText = Source.PrivateText } }, readOrdinals = Array.Empty<int>() }, AiAssistantResponsePolicy.JsonOptions)).ToArray();
        var selection = Protector.Protect(ActorId, conversation.Id, turn.Id, "answer", turn.PayloadRevision, count == 1 ? "{\"kind\":\"proposal\",\"ordinal\":1}"
            : JsonSerializer.Serialize(new { kind = "proposals", ordinals = Enumerable.Range(1, count) }, AiAssistantResponsePolicy.JsonOptions));
        var evidences = Protector.Protect(ActorId, conversation.Id, turn.Id, "evidences", turn.PayloadRevision, "[]");
        if (turn.Complete(turn.Fence, selection, evidences, now).IsFailure) throw new InvalidOperationException("The operation fixture must complete.");
        Store.Conversations.Add(conversation);
        Store.Turns.Add(turn);
        for (var index = 0; index < count; index++)
            Store.Tools.Add(AiAssistantToolExecution.Create(turn.Id, index + 1, $"fixture-call-{index + 1}", "fixture.proposal", 1, [], "", now,
                Protector.Protect(ActorId, conversation.Id, turn.Id, "tool:" + (index + 1), turn.PayloadRevision, outputs[index]), outputs[index].Length, "proposed"));
        Store.Receipts.Add(AiAssistantRequestReceipt.Create(ActorId, turn.RequestId, "fixture-fingerprint", "test", conversation.Id, turn.Id, now, now.AddDays(30), conversation.ChannelId, false));
        return (turn, proposals, occurredAtUtc);
    }
}

internal sealed class OperationsProtector : IAiConversationProtector
{
    private readonly RoundtripAssistantProtector inner = new();
    public int Reads { get; private set; }
    public string Protect(Guid owner, Guid conversation, Guid turn, string purpose, long revision, string plaintext) =>
        inner.Protect(owner, conversation, turn, purpose, revision, plaintext);
    public (Guid Owner, Guid Conversation, Guid Turn, string Purpose, long Revision) ContextOf(string ciphertext) => inner.ContextOf(ciphertext);
    public string? Unprotect(Guid owner, Guid conversation, Guid turn, string purpose, long revision, string ciphertext)
    {
        Reads++;
        return inner.Unprotect(owner, conversation, turn, purpose, revision, ciphertext);
    }
}

internal sealed class OperationsFingerprint : IAiAssistantRequestFingerprint
{
    public string ActiveKeyId => "fixture-key";
    public string Create(Guid owner, SubmitAiAssistantTurnRequest request, string keyId) => Hash(owner.ToString("D") + keyId + JsonSerializer.Serialize(
        request with { Attachment = request.Attachment is { } attachment ? attachment with { ExpiresAtUtc = default } : null }));
    public bool Matches(Guid owner, SubmitAiAssistantTurnRequest request, string keyId, string fingerprint) => Create(owner, request, keyId) == fingerprint;
    public string Create(AssistantOperationRequest request, string keyId) => Hash(keyId + JsonSerializer.Serialize(request));
    public bool Matches(AssistantOperationRequest request, string keyId, string fingerprint) => Create(request, keyId) == fingerprint;
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

internal sealed class OperationsStore(FakeTimeProvider clock, FakeUnitOfWork work) : IAiAssistantRepository, IAiAssistantReader, IAiConnectionRepository, IAiConnectionReader
{
    public List<AiConversation> Conversations { get; } = [];
    public List<AiAssistantTurn> Turns { get; } = [];
    public List<AiAssistantRequestReceipt> Receipts { get; } = [];
    public List<AiAssistantToolExecution> Tools { get; } = [];
    public AiConnectionRow Connection { get; set; } = new(AiProvider.OpenAI, "model", "cipher-key", true, 1);
    public int BudgetReads { get; private set; }
    public int ConnectionReads { get; private set; }
    public Guid? LastReadActor { get; private set; }
    public Guid? LastReadRequest { get; private set; }
    private void RequireTransaction()
    {
        if (!work.InTransaction) throw new InvalidOperationException("Operation writes and locks require their owning transaction.");
    }
    public Task LockAsync(CancellationToken ct) { RequireTransaction(); return Task.CompletedTask; }
    public Task LockBudgetAsync(CancellationToken ct) { RequireTransaction(); return Task.CompletedTask; }
    public Task LockActorAsync(Guid actor, CancellationToken ct) { RequireTransaction(); return Task.CompletedTask; }
    public Task LockConversationAsync(Guid conversation, CancellationToken ct) { RequireTransaction(); return Task.CompletedTask; }
    public Task<AiConversation?> GetConversationAsync(Guid actor, Guid conversation, CancellationToken ct) =>
        Task.FromResult(Conversations.SingleOrDefault(item => item.OwnerUserId == actor && item.Id == conversation && item.State == AiConversationState.Active));
    public Task<AiAssistantTurn?> GetTurnAsync(Guid turn, CancellationToken ct) => Task.FromResult(Turns.SingleOrDefault(item => item.Id == turn));
    public Task<IReadOnlyList<AiConversation>> ListConversationsAsync(IReadOnlyCollection<Guid> conversationIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AiConversation>>(Conversations.Where(item => conversationIds.Contains(item.Id)).ToArray());

    public Task<IReadOnlyList<AiAssistantTurn>> ListNamedTurnsAsync(Guid ownerUserId, IReadOnlyCollection<Guid> turnIds, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IReadOnlyList<AiAssistantNamedReceiptRow>> ListNamedReceiptsAsync(Guid ownerUserId, IReadOnlyCollection<Guid> requestIds,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<AiAssistantToolExecution>> ListToolsAsync(IReadOnlyCollection<Guid> turnIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AiAssistantToolExecution>>(Tools.Where(item => turnIds.Contains(item.TurnId)).ToArray());

    public Task<AiAssistantRequestReceipt?> GetReceiptAsync(Guid actor, Guid request, CancellationToken ct) =>
        Task.FromResult(Receipts.SingleOrDefault(item => item.OwnerUserId == actor && item.RequestId == request && item.ExpiresAtUtc > clock.GetUtcNow().UtcDateTime));
    // I4, review: how many times the claim asked for pending turns.
    public int PendingQueries { get; private set; }
    public Task<IReadOnlyList<AiAssistantTurn>> ListPendingAsync(int limit, CancellationToken ct)
    {
        PendingQueries++;
        return Task.FromResult<IReadOnlyList<AiAssistantTurn>>(Turns.Where(item => item.State == AiAssistantTurnState.Pending).Take(limit).ToArray());
    }
    public Task<AiAssistantTurn?> GetActiveForActorChannelAsync(Guid actor, string channelId, Guid? channelConversationId, CancellationToken ct) =>
        Task.FromResult(Turns.FirstOrDefault(item => item.OwnerUserId == actor && item.ChannelId == channelId && item.ChannelConversationId == channelConversationId && ReservesChannel(item)
            && item.State is AiAssistantTurnState.Pending or AiAssistantTurnState.Running));
    private static bool ReservesChannel(AiAssistantTurn turn)
    {
        var profile = AiAssistantChannelPolicy.Read(turn.ExecutionProfileJson);
        return profile.IsFailure || !AiAssistantChannelPolicy.IsTechnical(profile.Value.Purpose);
    }
    public Task<AiAssistantTurn?> GetActiveForConversationAsync(Guid conversation, CancellationToken ct) =>
        Task.FromResult(Turns.FirstOrDefault(item => item.ConversationId == conversation && item.State is AiAssistantTurnState.Pending or AiAssistantTurnState.Running));
    public Task<int> CountTurnsAsync(Guid conversation, CancellationToken ct) => Task.FromResult(Turns.Count(item => item.ConversationId == conversation));
    public int LatestAttachmentReads { get; private set; }
    public Task<AiAssistantAttachmentRow?> FindLatestAttachmentAsync(Guid conversation, CancellationToken ct)
    {
        LatestAttachmentReads++;
        var latest = Turns.Where(item => item.ConversationId == conversation && item.AttachmentKey is not null).MaxBy(item => item.Ordinal);
        return Task.FromResult(latest is null ? null
            : new AiAssistantAttachmentRow(latest.Id, latest.PayloadRevision, latest.ContentExpiresAtUtc, latest.AttachmentKey!, latest.ProtectedAttachment));
    }
    // Like the repository: readings count apart, the actor's in every channel; the others by channel and kind. What expired without
    // reserving a step gives its quota back (I1).
    public Task<AiAssistantBudgetCounts> CountBudgetAsync(Guid actor, DateTime fromUtc, DateTime toUtc, string? channelId, bool? isAudio, bool isDocument,
        CancellationToken ct)
    {
        BudgetReads++;
        var receipts = Receipts.Where(item => item.AcceptedAtUtc >= fromUtc && item.AcceptedAtUtc < toUtc && item.IsDocument == isDocument
            && !Turns.Any(turn => turn.Id == item.TurnId && turn.State == AiAssistantTurnState.Expired)).ToArray();
        return Task.FromResult(new AiAssistantBudgetCounts(receipts.Count(item => item.OwnerUserId == actor
                && (isDocument || channelId is null || isAudio is null || (item.ChannelId is null || item.ChannelId == channelId)
                    && (item.IsAudio is null || item.IsAudio == isAudio))),
            receipts.Length, Turns.Count(item => item.State == AiAssistantTurnState.Pending), Turns.Count(item => item.State == AiAssistantTurnState.Running)));
    }
    public Task<int> CountRunningAsync(CancellationToken ct) => Task.FromResult(Turns.Count(item => item.State == AiAssistantTurnState.Running));
    public void AddConversation(AiConversation conversation) { RequireTransaction(); Conversations.Add(conversation); }
    public void AddTurn(AiAssistantTurn turn) { RequireTransaction(); Turns.Add(turn); }
    public List<(Guid TurnId, AiAssistantTurnState State)> ScheduledExpiries { get; } = [];
    public void AddExpiry(AiAssistantTurn turn) { RequireTransaction(); ScheduledExpiries.Add((turn.Id, turn.State)); }
    public void AddReceipt(AiAssistantRequestReceipt receipt) { RequireTransaction(); Receipts.Add(receipt); }
    public void AddTool(AiAssistantToolExecution execution) { RequireTransaction(); Tools.Add(execution); }
    public Task<AiConnectionRow> FindAsync(CancellationToken ct) { ConnectionReads++; return Task.FromResult(Connection); }
    // While set, a request's acceptance is not found, as when another request with the same id has not committed yet.
    public bool HidesAcceptedRequests { get; set; }
    // The same for only the next lookups, counted down: a request that looks before the other one commits and again after.
    public int HiddenAcceptedLookups { get; set; }
    // Runs before each lookup: what changes between one lookup and the next (a permission taken away).
    public Action? BeforeLookup { get; set; }
    public Task<AiAssistantTurnRow?> FindTurnByRequestAsync(Guid actor, Guid request, CancellationToken ct)
    {
        BeforeLookup?.Invoke();
        LastReadActor = actor; LastReadRequest = request;
        if (HidesAcceptedRequests) return Task.FromResult<AiAssistantTurnRow?>(null);
        if (HiddenAcceptedLookups > 0)
        {
            HiddenAcceptedLookups--;
            return Task.FromResult<AiAssistantTurnRow?>(null);
        }
        var turn = Turns.SingleOrDefault(item => item.OwnerUserId == actor && item.RequestId == request);
        return Task.FromResult(turn is null ? null : Project(turn));
    }
    public Task<AiAssistantCancellationStateRow?> FindCancellationStateAsync(Guid turnId, CancellationToken ct) => throw new NotSupportedException();
    public Task<AiAssistantTurnRow?> FindTurnAsync(Guid turnId, CancellationToken ct)
    {
        var turn = Turns.SingleOrDefault(item => item.Id == turnId);
        return Task.FromResult(turn is null ? null : Project(turn));
    }
    private AiAssistantTurnRow Project(AiAssistantTurn turn)
    {
        var conversation = Conversations.Single(item => item.Id == turn.ConversationId);
        return new(turn.Id, turn.OwnerUserId, turn.ConversationId, turn.RequestId, turn.Ordinal, turn.State, turn.Stage, turn.Revision,
            conversation.Revision, conversation.RequiredPermissions, turn.ProtectedQuestion, turn.ProtectedAnswer, turn.ProtectedEvidences,
            turn.PayloadRevision, turn.Culture, turn.TimeZoneId, turn.Provider, turn.Model, turn.ConnectionRevision, turn.AttemptId, turn.Fence,
            turn.SubmittedAtUtc, turn.ContentExpiresAtUtc, turn.DeadlineAtUtc, turn.CancelRequestedAtUtc, turn.ProviderSteps, turn.ToolCalls,
            turn.ToolBytes, turn.InputTokens, turn.OutputTokens, turn.UsageUnknown, turn.FailureCode)
        { AudioSeconds = turn.AudioSeconds, ChannelId = conversation.ChannelId, ExecutionProfileJson = turn.ExecutionProfileJson,
            AttachmentKey = turn.AttachmentKey, AttachmentSha256 = turn.AttachmentSha256, AttachmentSize = turn.AttachmentSize,
            ToolResults = Tools.Where(tool => tool.TurnId == turn.Id).Select(tool => new AiAssistantToolResultRow(tool.Ordinal, tool.ToolId, tool.Version, tool.ProtectedResult)).ToArray() };
    }
    public Task<AiConnection?> GetAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task<AiConnectionChange?> GetChangeAsync(Guid actor, Guid request, CancellationToken ct) => throw new NotSupportedException();
    public void Add(AiConnection connection) => throw new NotSupportedException();
    public void AddChange(AiConnectionChange change) => throw new NotSupportedException();
    public Task DeleteExpiredChangesAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task<AiConnectionChangeResponse?> FindChangeAsync(Guid actor, Guid request, CancellationToken ct) => throw new NotSupportedException();
    // A Home conversation with its first turn, like the reader: the question, the transcript and the key, never the sealed spreadsheet.
    public Task<AiConversationRow?> FindConversationAsync(Guid actor, Guid conversation, CancellationToken ct)
    {
        var found = Conversations.SingleOrDefault(item => item.OwnerUserId == actor && item.Id == conversation && item.ChannelId == "home");
        if (found is null) return Task.FromResult<AiConversationRow?>(null);
        var first = Turns.SingleOrDefault(turn => turn.ConversationId == found.Id && turn.Ordinal == 1);
        return Task.FromResult<AiConversationRow?>(new AiConversationRow(found.Id, found.OwnerUserId, found.State, found.Revision, found.LastActivityAtUtc,
            [.. found.RequiredPermissions], Turns.FirstOrDefault(turn => turn.ConversationId == found.Id && turn.State is AiAssistantTurnState.Pending or AiAssistantTurnState.Running)?.RequestId,
            first is null ? null : new AiConversationQuestionRow(first.Id, first.PayloadRevision, first.ProtectedQuestion, first.ContentExpiresAtUtc)
                { ProtectedTranscript = first.ProtectedTranscript, AttachmentKey = first.AttachmentKey }));
    }
    public Task<PagedResult<AiConversationRow>> ListConversationsAsync(Guid actor, ListAiConversationsRequest request, CancellationToken ct) => throw new NotSupportedException();
    public Task<PagedResult<AiAssistantTurnRow>> ListTurnsAsync(Guid actor, Guid conversation, ListAiAssistantTurnsRequest request, CancellationToken ct)
    {
        var rows=Turns.Where(turn=>turn.OwnerUserId==actor && turn.ConversationId==conversation).OrderByDescending(turn=>turn.Ordinal).ToArray();
        return Task.FromResult(new PagedResult<AiAssistantTurnRow>(rows.Skip((request.Page-1)*request.PageSize).Take(request.PageSize).Select(Project).ToArray(),request.Page,request.PageSize,rows.Length));
    }
    public Task<IReadOnlyList<Guid>> ListRetainedAudioRequestIdsAsync(IReadOnlyCollection<Guid> audioRequestIds, CancellationToken cancellationToken) => throw new NotSupportedException();
    // Like the reader, a row never brings its sealed spreadsheet: who uses one asks for it, and the test sees who asked.
    public List<Guid> AttachmentReads { get; } = [];
    public Task<IReadOnlyDictionary<Guid, string>> ListProtectedAttachmentsAsync(Guid owner, IReadOnlyCollection<Guid> turnIds, CancellationToken ct)
    {
        AttachmentReads.AddRange(turnIds);
        return Task.FromResult<IReadOnlyDictionary<Guid, string>>(Turns.Where(turn => turn.OwnerUserId == owner && turnIds.Contains(turn.Id)
            && turn.ProtectedAttachment is not null && Conversations.Any(item => item.Id == turn.ConversationId && item.State == AiConversationState.Active))
            .ToDictionary(turn => turn.Id, turn => turn.ProtectedAttachment!));
    }
    public Task<IReadOnlyList<string>> ListRetainedAttachmentKeysAsync(IReadOnlyCollection<string> attachmentKeys, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<string>>(Turns.Where(turn => turn.AttachmentKey is { } key && attachmentKeys.Contains(key) && turn.ProtectedAttachment is not null
            && turn.ContentExpiresAtUtc > clock.GetUtcNow().UtcDateTime).Select(turn => turn.AttachmentKey!).Distinct().ToArray());
    // Like the reader: the operations of a channel by their request that can still be used and keep their content.
    public Task<IReadOnlyList<Guid>> ListRetainedRequestIdsAsync(string channelId, IReadOnlyCollection<Guid> requestIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(Turns.Where(turn => turn.ChannelId == channelId && requestIds.Contains(turn.RequestId) && turn.ProtectedQuestion is not null
            && turn.ContentExpiresAtUtc > clock.GetUtcNow().UtcDateTime
            && turn.State is AiAssistantTurnState.Pending or AiAssistantTurnState.Running or AiAssistantTurnState.Completed)
            .Select(turn => turn.RequestId).Distinct().ToArray());
    // The bootstrap only asks whether Home is at capacity: here nothing is ever waiting for a worker. The measurement is the worker's (I20).
    public Task<int> CountPendingAsync(CancellationToken ct) => Task.FromResult(0);
    public Task<AiAssistantWorkloadRow> FindWorkloadAsync(DateTime now, int grace, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<AiAssistantTurn>> ListExpiredAsync(DateTime now, int pending, int grace, int limit, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<AiAssistantTurn>> ListPurgeableAsync(DateTime now, AiAssistantUnnamedSources unnamed, AiAssistantHomeRetention? home, int limit,
        CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<AiAssistantNamedSourceRow>> ListNamedSourcesAsync(Guid owner, Guid conversation, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<AiConversation>> ListDeletedOwnerConversationsAsync(int limit, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<AiConversation>> ListRemovableConversationsAsync(DateTime now, AiAssistantHomeRetention? home, int limit, CancellationToken ct) =>
        throw new NotSupportedException();
    public Task<IReadOnlyList<AiAssistantRequestReceipt>> ListExpiredReceiptsAsync(DateTime now, DateTime businessDayStartUtc, AiAssistantHomeRetention? home,
        int limit, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<AiAssistantToolExecution>> ListToolsAsync(Guid turn, CancellationToken ct) => Task.FromResult<IReadOnlyList<AiAssistantToolExecution>>(Tools.Where(item => item.TurnId == turn).ToArray());
    public void RemoveTool(AiAssistantToolExecution execution) => throw new NotSupportedException();
    public void RemoveReceipt(AiAssistantRequestReceipt receipt) => throw new NotSupportedException();
    public void RemoveConversation(AiConversation conversation) => throw new NotSupportedException();
    public Task<IReadOnlyList<AiUsageTurnRow>> ListTurnUsageAsync(IReadOnlyCollection<Guid> conversationIds, CancellationToken ct) => throw new NotSupportedException();
    public Task<AiUsageMonth?> GetUsageMonthAsync(DateOnly month, AiProvider provider, string model, CancellationToken ct) => throw new NotSupportedException();
    public void AddUsageMonth(AiUsageMonth usage) => throw new NotSupportedException();
}
