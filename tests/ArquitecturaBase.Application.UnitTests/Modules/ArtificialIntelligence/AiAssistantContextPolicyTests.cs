using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Resources;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using Microsoft.Extensions.Time.Testing;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using Microsoft.Extensions.Logging.Testing;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed partial class AiAssistantContextPolicyTests
{
    [Theory]
    [InlineData("es", "en", "Política del asistente versión 1.", "Respondé en español rioplatense con voseo.")]
    [InlineData("en", "es", "Assistant policy version 1.", "Reply in English.")]
    public async Task Prompt_uses_the_captured_turn_language_after_the_request_scope_has_changed(string capturedCulture, string ambientCulture, string prefix, string instruction)
    {
        var host = new Host(capturedCulture);
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(ambientCulture);
            var result = await host.Policy.PrepareAsync(host.Claim, TestContext.Current.CancellationToken);
            Assert.True(result.IsSuccess);
            Assert.StartsWith(prefix, result.Value.ProviderRequest.SystemPrompt, StringComparison.Ordinal);
            Assert.Contains(instruction, result.Value.ProviderRequest.SystemPrompt, StringComparison.Ordinal);
            Assert.Contains("assistant_answer", result.Value.ProviderRequest.SystemPrompt, StringComparison.Ordinal);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }

    [Fact]
    public async Task An_expired_history_gap_starts_fresh_context_without_decrypting_older_turns()
    {
        var host = new Host("es");
        var current = host.Reader.Row;
        host.Reader.History = [
            current,
            current with { Id = Guid.NewGuid(), Ordinal = 2, State = AiAssistantTurnState.Expired, ProtectedQuestion = null },
            current with { Id = Guid.NewGuid(), Ordinal = 1, State = AiAssistantTurnState.Completed, ProtectedQuestion = "older-content" }
        ];
        var result = await host.Policy.PrepareAsync(host.Claim, TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        var message = Assert.Single(result.Value.ProviderRequest.Messages);
        Assert.Equal("Current question" + host.HomeTime, message.Text);
        Assert.Equal(1, host.Protector.Decryptions);
    }

    [Fact]
    public async Task A_turn_taken_by_another_copy_is_not_prepared()
    {
        var host = new Host("es");
        host.Reader.Row = host.Reader.Row with { Fence = host.Claim.Fence + 1, AttemptId = Guid.NewGuid() };

        var result = await host.Policy.PrepareAsync(host.Claim, TestContext.Current.CancellationToken);

        Assert.Equal(AiAssistantErrors.FenceRejected, result.Error);
        Assert.Equal(0, host.Protector.Decryptions);
    }

    [Fact]
    public async Task A_conversation_with_data_the_person_can_no_longer_see_is_blocked()
    {
        var host = new Host("es");
        host.Reader.Row = host.Reader.Row with { RequiredPermissions = ["fictional.secret.read"] };

        var result = await host.Policy.PrepareAsync(host.Claim, TestContext.Current.CancellationToken);

        Assert.Equal(AiAssistantErrors.ContentBlocked, result.Error);
        Assert.Equal(0, host.Protector.Decryptions);
    }

    [Fact]
    public async Task A_changed_model_invalidates_a_common_turn()
    {
        var host = new Host("es");
        host.Reader.Row = host.Reader.Row with { Model = "accepted-model" };

        var result = await host.Policy.PrepareAsync(host.Claim, TestContext.Current.CancellationToken);

        Assert.Equal(AiAssistantErrors.ConnectionChanged, result.Error);
        Assert.Equal(0, host.Protector.Decryptions);
    }

    private sealed class Host
    {
        public InMemoryUserAccounts Users { get; } = new();
        public FakePermissionService Permissions { get; } = new();
        public AiAssistantAccessGuard Guard { get; }
        public Guid UserId { get; }
        public Reader Reader { get; }
        public Protector Protector { get; } = new();
        public SecretProtector Secrets { get; } = new();
        public FakeLogger<AiAssistantResponsePolicy> Log { get; } = new();
        public AiAssistantClaimResponse Claim { get; }
        public AiAssistantContextPolicy Policy { get; }
        // I15: a Home turn ends its current message with the time of the request and the zone of the profile.
        public string HomeTime => "\n\n" + string.Format(CultureInfo.InvariantCulture, AssistantTexts.Prompt("Prompt.SourceTime", Reader.Row.Culture),
            Reader.Row.SubmittedAtUtc.ToString("O", CultureInfo.InvariantCulture), Reader.Row.TimeZoneId);
        public Host(string culture, int[]? profileVersions = null, AiAssistantLimits? limits = null, IAssistantCapabilitySource[]? sources = null)
        {
            var users = Users;
            var actor = users.AddUser("fictional@example.test");
            UserId = actor.Id;
            var permissions = Permissions;
            permissions.Permissions[actor.Id] = [ArtificialIntelligencePermissions.AssistantUse];
            var clock = new FakeTimeProvider();
            limits ??= new AiAssistantLimits();
            var now = clock.GetUtcNow().UtcDateTime;
            Reader = new Reader(new(Guid.NewGuid(), actor.Id, Guid.NewGuid(), Guid.NewGuid(), 3, AiAssistantTurnState.Running,
                "preparing", 2, 1, [], "current-content", null, null, 1, culture, "UTC", AiProvider.OpenAI, "model", 1,
                Guid.NewGuid(), 1, now, now.AddDays(30), now.AddSeconds(90), null, 0, 0, 0, null, null, false, null));
            var profile = new AiAssistantExecutionProfileSnapshot("home", 1, "home-system", 1,
                new("home", actor.Id, null, culture, "UTC", new([ArtificialIntelligencePermissions.AssistantUse], []), [], [new("assistant_answer", 1)]));
            Reader.Row = Reader.Row with { ExecutionProfileJson = JsonSerializer.Serialize(profile, AiAssistantResponsePolicy.JsonOptions) };
            var row = Reader.Row;
            Claim = new(row.Id, actor.Id, row.ConversationId, row.RequestId, row.Fence, row.AttemptId!.Value, row.DeadlineAtUtc!.Value, culture);
            var profiles = (profileVersions ?? [1]).Select(version => new AiAssistantModelProfile(AiProvider.OpenAI, "model", limits.ContextBytes, true, true) { Id = "home", Version = version }).ToArray();
            var catalog = new AiAssistantCapabilityCatalogPolicy(sources ?? [], permissions);
            var guard = new AiAssistantAccessGuard(users, permissions, new AiAssistantTextProfilePolicy(profiles, limits, NoConnectionChecks.Instance),
                new FakeCurrentUser { UserId = actor.Id }, catalog, new([], [], new MemoryPrivateFileStore()), FictionalCredentials.Policy);
            Guard = guard;
            Policy = AssistantEngine.Contexts(Reader, new ConnectionReader(), guard, new AiAssistantResponsePolicy(Protector, clock, catalog, Log),
                new AiConnectionCandidatePolicy(Secrets, new FictionalCredentials.KeyRing()), catalog, limits, clock);
        }
    }
    private sealed class Protector : IAiConversationProtector
    {
        public int Decryptions { get; private set; }
        public Dictionary<string, string> Contents { get; } = [];
        // I8: ciphertexts the installation can no longer decrypt (a corrupted row or a key retired too early).
        public HashSet<string> Unreadable { get; } = [];
        public string Protect(Guid ownerUserId, Guid conversationId, Guid turnId, string purpose, long payloadRevision, string plaintext) => throw new NotSupportedException();
        public string? Unprotect(Guid ownerUserId, Guid conversationId, Guid turnId, string purpose, long payloadRevision, string ciphertext)
        {
            Decryptions++;
            if (Unreadable.Contains(ciphertext)) return null;
            if (Contents.TryGetValue(ciphertext, out var content)) return content;
            return ciphertext switch
            {
                "current-content" => "Current question",
                "transcript-content" => "Dictated request",
                "blank-content" => "   ",
                _ => throw new InvalidOperationException("Older history must not be decrypted."),
            };
        }
    }
    private sealed class SecretProtector : IAiSecretProtector
    {
        // I7, review: false stands for a saved key the installation can no longer decrypt.
        public bool Readable { get; set; } = true;
        public string Protect(AiCredentialScope provider, string apiKey) => throw new NotSupportedException();
        public string? Unprotect(AiCredentialScope provider, string protectedApiKey) => Readable ? "fictional-key" : null;
        public bool CanUnprotect(AiCredentialScope provider, string protectedApiKey) => Unprotect(provider, protectedApiKey) is not null;
    }
    private sealed class ConnectionReader : IAiConnectionReader
    {
        public Task<AiConnectionRow> FindAsync(CancellationToken cancellationToken) => Task.FromResult(new AiConnectionRow(AiProvider.OpenAI, "model", "encrypted-key", true, 1));
        public Task<AiConnectionChangeResponse?> FindChangeAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
    private sealed class Reader(AiAssistantTurnRow row) : IAiAssistantReader
    {
        public AiAssistantTurnRow Row { get; set; } = row;
        public IReadOnlyList<AiAssistantTurnRow> History { get; set; } = [];
        public List<Guid> AttachmentReads { get; } = [];
        public Task<AiAssistantCancellationStateRow?> FindCancellationStateAsync(Guid turnId, CancellationToken ct) => throw new NotSupportedException();
        public Task<AiAssistantTurnRow?> FindTurnAsync(Guid turnId, CancellationToken cancellationToken) => Task.FromResult<AiAssistantTurnRow?>(Row with { ProtectedAttachment = null });
        public Task<PagedResult<AiAssistantTurnRow>> ListTurnsAsync(Guid ownerUserId, Guid conversationId, ListAiAssistantTurnsRequest request, CancellationToken cancellationToken) => Task.FromResult(new PagedResult<AiAssistantTurnRow>(History.Select(turn => turn with { ProtectedAttachment = null }).ToArray(), 1, request.PageSize, History.Count));
        public Task<IReadOnlyDictionary<Guid, string>> ListProtectedAttachmentsAsync(Guid ownerUserId, IReadOnlyCollection<Guid> turnIds, CancellationToken cancellationToken)
        {
            AttachmentReads.AddRange(turnIds);
            return Task.FromResult<IReadOnlyDictionary<Guid, string>>(History.Prepend(Row).DistinctBy(turn => turn.Id)
                .Where(turn => turnIds.Contains(turn.Id) && turn.ProtectedAttachment is not null).ToDictionary(turn => turn.Id, turn => turn.ProtectedAttachment!));
        }
        public Task<IReadOnlyList<Guid>> ListRetainedAudioRequestIdsAsync(IReadOnlyCollection<Guid> audioRequestIds, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<string>> ListRetainedAttachmentKeysAsync(IReadOnlyCollection<string> attachmentKeys, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> ListRetainedRequestIdsAsync(string channelId, IReadOnlyCollection<Guid> requestIds, CancellationToken cancellationToken) => throw new NotSupportedException();
        // I20: the bootstrap asks only for the pending turns; measuring the whole table is the worker's.
        public int Pending { get; set; }
        public Task<int> CountPendingAsync(CancellationToken cancellationToken) => Task.FromResult(Pending);
        public Task<AiAssistantWorkloadRow> FindWorkloadAsync(DateTime nowUtc, int leaseGraceSeconds, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Opening Home must not measure the whole table.");
        public Task<AiConversationRow?> FindConversationAsync(Guid ownerUserId, Guid conversationId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<AiAssistantTurnRow?> FindTurnByRequestAsync(Guid ownerUserId, Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<PagedResult<AiConversationRow>> ListConversationsAsync(Guid ownerUserId, ListAiConversationsRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
