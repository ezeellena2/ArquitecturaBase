using System.Text.Encodings.Web;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Resources;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

// AB-352: the whole request each kind of turn sends to the model, byte by byte and with the order of its functions, against the files of
// Fixtures/llm-request-*.json. Reorganizing the engine never changes them: a difference is a change of what the model receives.
public sealed partial class AiAssistantContextPolicyTests
{
    private const string SnapshotZone = "America/Argentina/Buenos_Aires";
    private const string SnapshotSha256 = "abababababababababababababababababababababababababababababababab";
    private static readonly DateTime SnapshotTimeUtc = new(2026, 11, 14, 13, 5, 0, DateTimeKind.Utc);
    // The line break is fixed, and none of the content has one of its own that a checkout could change.
    private static readonly JsonSerializerOptions SnapshotJson = new() { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    [Theory]
    [InlineData("home")]
    [InlineData("home-history")]
    [InlineData("home-dictated-sealed-v1")]
    [InlineData("home-spreadsheet")]
    [InlineData("home-document")]
    [InlineData("home-external-tools")]
    [InlineData("channel")]
    [InlineData("channel-business-query")]
    [InlineData("audio")]
    [InlineData("document-reading")]
    public async Task Each_kind_of_turn_sends_the_same_request_to_the_model(string kind)
    {
        var (host, policy) = await SnapshotTurnAsync(kind);

        var result = await policy.PrepareAsync(host.Claim, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        var request = result.Value.ProviderRequest;
        if (result.Value.ExecutionProfile is { InstructionsId: "home-system", InstructionsVersion: 3 } profile)
        {
            // Only the base prompt changes. Compare the previous seal with the original snapshot below.
            SealSnapshot(host, profile with { InstructionsVersion = 2 });
            var previous = await policy.PrepareAsync(host.Claim, TestContext.Current.CancellationToken);
            Assert.True(previous.IsSuccess, previous.IsFailure ? previous.Error.Code : null);
            var oldRequest = previous.Value.ProviderRequest;
            var culture = profile.ChannelContext.Culture;
            var oldPrompt = AssistantTexts.Prompt("Prompt.SystemV2", culture);
            Assert.StartsWith(oldPrompt, oldRequest.SystemPrompt, StringComparison.Ordinal);
            var newPrompt = AssistantTexts.Prompt("Prompt.SystemV3", culture) + oldRequest.SystemPrompt[oldPrompt.Length..];
            Assert.Equal(SerializeRequest(oldRequest with { SystemPrompt = newPrompt }), SerializeRequest(request));
            request = oldRequest;
        }
        Assert.Equal(await SnapshotAsync(kind), SerializeRequest(request) + "\n");
    }

    // The mark of an external tool is not part of its JSON.
    private static string SerializeRequest(LlmConversationRequest request) =>
        JsonSerializer.Serialize(new { Request = request, ValidatedByOwner = request.Tools.Where(tool => tool.ValidatedByOwner).Select(tool => tool.Name) }, SnapshotJson);

    private static async Task<string> SnapshotAsync(string kind)
    {
        await using var stream = typeof(AiAssistantContextPolicyTests).Assembly.GetManifestResourceStream($"LlmRequest.llm-request-{kind}.json")
            ?? throw new InvalidOperationException($"The fixture llm-request-{kind}.json is missing.");
        using var reader = new StreamReader(stream);
        // Git may check the file out with CRLF.
        return (await reader.ReadToEndAsync(TestContext.Current.CancellationToken)).ReplaceLineEndings("\n");
    }

    private static async Task<(Host Host, AiAssistantContextPolicy Policy)> SnapshotTurnAsync(string kind)
    {
        switch (kind)
        {
            case "home":
                return await SnapshotHomeAsync("es");
            case "home-history":
                return SnapshotHistory(await SnapshotHomeAsync("es"));
            case "home-dictated-sealed-v1":
                return SnapshotDictated();
            case "home-spreadsheet":
            {
                var host = SnapshotHost("es");
                Attach(host);
                return await SnapshotHomeAsync(host, "es", AssistantAttachmentKind.Spreadsheet);
            }
            case "home-document":
            {
                var host = SnapshotHost("en");
                AttachDocument(host, FictionalAttachment.DocumentInput(host.Reader.Row.ContentExpiresAtUtc, DocumentKey,
                    moreDocuments: [FictionalAttachment.Document("Segundo comprobante", "segundo.pdf", 'e')]));
                return await SnapshotHomeAsync(host, "en", AssistantAttachmentKind.Document);
            }
            case "home-external-tools":
                return await SnapshotHomeAsync("en", external: true);
            case "channel":
                return SnapshotChannel();
            case "channel-business-query":
                return SnapshotBusinessQuery();
            default:
                return SnapshotTechnical(kind);
        }
    }

    // Home as it is accepted today: its five queries in their order and then what each owner offers in Home, by its Id.
    private static Host SnapshotHost(string culture, bool external = false)
    {
        AssistantCapabilityDefinition[] definitions = [.. HomeQueryIds.Reverse().Select(id => PreparedAssistantCapabilitySource.Definition(id)),
            Offered("fixture.offered-second"), Offered("fixture.offered-first"),
            Offered("fixture.spreadsheet-only") with { Attachment = AssistantCapabilityAttachment.Spreadsheet },
            Offered("fixture.document-only") with { Attachment = AssistantCapabilityAttachment.Document }];
        var family = PreparedAssistantCapabilitySource.Definition("external.family") with { ExternalToolFamily = true, OfferedInHome = true };
        var source = new PreparedAssistantCapabilitySource(external ? [.. definitions, family] : definitions);
        if (external) source.ExternalTools = [ExternalOffer(family, "opaque_second"), ExternalOffer(family, "opaque_first")];
        var host = new Host(culture, sources: [source, new RoundtripAssistantSource()]);
        host.Permissions.Permissions[host.UserId] = [ArtificialIntelligencePermissions.AssistantUse, "catalog.read"];
        host.Reader.Row = host.Reader.Row with { SubmittedAtUtc = SnapshotTimeUtc, TimeZoneId = SnapshotZone };
        return host;
    }

    private static AssistantCapabilityDefinition Offered(string id) =>
        PreparedAssistantCapabilitySource.Definition(id, 1, AssistantCapabilityKind.Proposal) with { OfferedInHome = true };

    private static AssistantExternalToolOffer ExternalOffer(AssistantCapabilityDefinition family, string name) =>
        new(new(family.Id, family.Version), name, "Read the public catalog.", family.InputSchemaJson, "catalog.read", "selection-" + name);

    private static Task<(Host, AiAssistantContextPolicy)> SnapshotHomeAsync(string culture, bool external = false) =>
        SnapshotHomeAsync(SnapshotHost(culture, external), culture, AssistantAttachmentKind.None);

    private static async Task<(Host, AiAssistantContextPolicy)> SnapshotHomeAsync(Host host, string culture, AssistantAttachmentKind attachment)
    {
        var connection = await new ConnectionReader().FindAsync(TestContext.Current.CancellationToken);
        var captured = await host.Guard.CaptureHomeProfileAsync(connection, host.UserId, culture, SnapshotZone, attachment, TestContext.Current.CancellationToken);
        Assert.True(captured.IsSuccess);
        Assert.Equal(("home-system", 3), (captured.Value.InstructionsId, captured.Value.InstructionsVersion));
        SealSnapshot(host, captured.Value);
        return (host, host.Policy);
    }

    private static void SealSnapshot(Host host, AiAssistantExecutionProfileSnapshot profile) => host.Reader.Row = host.Reader.Row with
    {
        ChannelId = profile.ChannelContext.ChannelId, TimeZoneId = profile.ChannelContext.TimeZoneId,
        ExecutionProfileJson = JsonSerializer.Serialize(profile, AiAssistantResponsePolicy.JsonOptions),
    };

    // From the newest to the oldest: a proposal with its explanation, a dictated turn and one that brought only a spreadsheet.
    private static (Host, AiAssistantContextPolicy) SnapshotHistory((Host Host, AiAssistantContextPolicy Policy) turn)
    {
        var host = turn.Host;
        var contents = host.Protector.Contents;
        contents["proposal-question"] = "Armá una propuesta";
        contents["proposal-answer"] = """{"kind":"proposal","ordinal":1,"text":"Te propongo esto.","evidenceIds":[]}""";
        contents["proposal-result"] = """{"output":{"state":"proposed","proposalId":"50000000-0000-0000-0000-000000000001","payload":{"resourceId":"40000000-0000-0000-0000-000000000007","privateText":"Contenido propuesto"}},"readOrdinals":[]}""";
        contents["dictated-question"] = "Pregunta escrita";
        contents["dictated-transcript"] = "Pregunta dictada";
        contents["plain-answer"] = """{"kind":"answer","text":"Respuesta anterior","evidenceIds":[]}""";
        contents["older-attachment"] = FictionalAttachment.Json(FictionalAttachment.Input(host.Reader.Row.ContentExpiresAtUtc));
        var current = host.Reader.Row = host.Reader.Row with { Ordinal = 4 };
        AiAssistantTurnRow Earlier(int ordinal, string question, string answer) => current with
        {
            Id = new Guid(ordinal, 0, 0, new byte[8]), Ordinal = ordinal, State = AiAssistantTurnState.Completed, ProtectedQuestion = question, ProtectedAnswer = answer,
        };
        host.Reader.History =
        [
            current,
            Earlier(3, "proposal-question", "proposal-answer") with { ToolResults = [new(1, "fixture.proposal", 1, "proposal-result")] },
            Earlier(2, "dictated-question", "plain-answer") with { AudioRequestId = new Guid(9, 0, 0, new byte[8]), ProtectedTranscript = "dictated-transcript" },
            Earlier(1, "blank-content", "plain-answer") with { AttachmentKey = "fixture/attachments/clientes.xlsx", ProtectedAttachment = "older-attachment" },
        ];
        return turn;
    }

    // A turn accepted with the first instructions and the first answer, which are still read.
    private static (Host, AiAssistantContextPolicy) SnapshotDictated()
    {
        var host = SnapshotHost("es");
        host.Reader.Row = host.Reader.Row with { AudioRequestId = new Guid(9, 0, 0, new byte[8]), ProtectedTranscript = "transcript-content" };
        SealSnapshot(host, new("home", 1, "home-system", 1, new("home", host.UserId, null, "es", SnapshotZone,
            new([ArtificialIntelligencePermissions.AssistantUse], []), [new("system.help", 1), new("users.summary", 1)], [new("assistant_answer", 1)])));
        return (host, host.Policy);
    }

    // A channel keeps the order it asks, not the catalog's; a preload is not a function.
    private static (Host, AiAssistantContextPolicy) SnapshotChannel()
    {
        var host = SnapshotHost("en");
        SealSnapshot(host, new("home", 1, "capabilities-v1", 1, new("fixture-channel", host.UserId, null, "en", SnapshotZone, new([], []),
            [new("fixture.offered-second", 1), new("users.summary", 1), new("fixture.offered-first", 1)], [new("assistant_proposal", 2)])
            { PreloadedCapabilities = [new("roles.list", 1)] }) { OccurredAtUtc = SnapshotTimeUtc.AddMinutes(-5) });
        return (host, host.Policy);
    }

    // The personal read names its sources, adds its instructions and leaves its earlier answer out of the history.
    private static (Host, AiAssistantContextPolicy) SnapshotBusinessQuery(string culture = "es", bool home = false, int version = 1)
    {
        var host = new Host(culture, sources: [new PreparedAssistantCapabilitySource([PreparedAssistantCapabilitySource.Definition()]), new SnapshotPersonalSource()]);
        SealSnapshot(host, new("home", 1, home ? "home-system" : "capabilities-v1", version,
            new(home ? "home" : "fixture-channel", host.UserId, null, culture, SnapshotZone,
                new(home ? [ArtificialIntelligencePermissions.AssistantUse] : [], []),
                [new("users.summary", 1), AssistantReadProposal.Reference], home ? [new("assistant_answer", 2)] : [new("assistant_proposal", 1)]))
            { OccurredAtUtc = SnapshotTimeUtc });
        host.Protector.Contents["query-question"] = "Consulta anterior";
        host.Protector.Contents["query-answer"] = """{"kind":"answer","text":"Dato que no vuelve al modelo","evidenceIds":[]}""";
        var current = host.Reader.Row;
        host.Reader.History = [current, current with { Id = new Guid(2, 0, 0, new byte[8]), Ordinal = 2, State = AiAssistantTurnState.Completed,
            ProtectedQuestion = "query-question", ProtectedAnswer = "query-answer", ToolResults = [new(1, AssistantReadProposal.Reference.Id, 1, "unread-result")] }];
        return (host, host.Policy);
    }

    // The technical turns take their model from a profile the host does not declare: the same pieces with one of each.
    private static (Host, AiAssistantContextPolicy) SnapshotTechnical(string kind)
    {
        var host = SnapshotHost("es");
        var (limits, clock) = (new AiAssistantLimits(), new FakeTimeProvider());
        var catalog = new AiAssistantCapabilityCatalogPolicy([], host.Permissions);
        var guard = new AiAssistantAccessGuard(host.Users, host.Permissions, new AiAssistantTextProfilePolicy([], limits, NoConnectionChecks.Instance),
            new FakeCurrentUser { UserId = host.UserId }, catalog, new([new(AiProvider.OpenAI, "audio-model", "fixture-audio", 1, ["audio/ogg"], 1_000_000)],
                [new(AiProvider.OpenAI, "vision-model", "fixture-document", 1, ["application/pdf"], 1_000_000, 5) { SupportsReasoningEffort = true }],
                new MemoryPrivateFileStore()), FictionalCredentials.Policy);
        var expiresAtUtc = host.Reader.Row.ContentExpiresAtUtc;
        if (kind == "audio")
        {
            host.Protector.Contents["current-content"] = JsonSerializer.Serialize(new AssistantAudioInput("fixture/audio/nota.ogg", "nota.ogg",
                "audio/ogg; codecs=opus", 2048, SnapshotSha256, expiresAtUtc), AiAssistantResponsePolicy.JsonOptions);
            host.Reader.Row = host.Reader.Row with { Model = "audio-model" };
            SealSnapshot(host, new("fixture-audio", 1, "audio-none-v1", 1, AiAssistantChannelPolicy.HomeAudio(host.UserId, "es", SnapshotZone))
                { Purpose = AiAssistantPurpose.NormalizeAudio, OccurredAtUtc = SnapshotTimeUtc });
        }
        else
        {
            host.Protector.Contents["current-content"] = AiAssistantDocumentPolicy.Serialize(new("fixture/documents/comprobante.pdf", "Comprobante.pdf",
                "application/pdf", 4096, SnapshotSha256, 2, expiresAtUtc));
            host.Reader.Row = host.Reader.Row with { Model = "vision-model" };
            SealSnapshot(host, new("fixture-document", 1, "document-read-v1", 1, AiAssistantChannelPolicy.HomeDocument(host.UserId, "es", SnapshotZone))
                { Purpose = AiAssistantPurpose.ReadDocument, OccurredAtUtc = SnapshotTimeUtc });
        }
        return (host, AssistantEngine.Contexts(host.Reader, new ConnectionReader(), guard, new AiAssistantResponsePolicy(host.Protector, clock, catalog, host.Log),
            new AiConnectionCandidatePolicy(host.Secrets, new FictionalCredentials.KeyRing()), catalog, limits, clock));
    }

    private sealed class SnapshotPersonalSource : IAssistantPersonalReadSource
    {
        public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
            [PreparedAssistantCapabilitySource.Definition(AssistantReadProposal.Reference.Id, 1, AssistantCapabilityKind.Proposal)];
        public Task<IReadOnlyList<string>> ListSourceCodesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>(["ventas", "compras"]);
        public Task<bool> CanDeliverAsync(AssistantChannelContext context, AssistantReadProposal proposal, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson) => throw new NotSupportedException();
    }
}
