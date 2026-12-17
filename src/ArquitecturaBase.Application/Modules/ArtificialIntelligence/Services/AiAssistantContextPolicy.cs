using System.Globalization;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Resources;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantContextPolicy(IAiAssistantReader reader, IAiConnectionReader connections, AiAssistantAccessGuard guard, AiAssistantResponsePolicy responsePolicy, AiConnectionCandidatePolicy credentialPolicy, AiAssistantCapabilityCatalogPolicy capabilities, AiAssistantLimits limits, TimeProvider timeProvider)
{
    private const string AnswerSchema = "{\"type\":\"object\",\"properties\":{\"kind\":{\"type\":\"string\",\"enum\":[\"answer\",\"clarification\",\"unsupported\"]},\"text\":{\"type\":\"string\"},\"evidenceIds\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}},\"required\":[\"kind\",\"text\",\"evidenceIds\"],\"additionalProperties\":false}";
    private const string AnswerSchemaV2 = "{\"type\":\"object\",\"properties\":{\"kind\":{\"type\":\"string\",\"enum\":[\"answer\",\"clarification\",\"unsupported\",\"proposal\"]},\"text\":{\"type\":\"string\"},\"evidenceIds\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}},\"proposalId\":{\"type\":[\"string\",\"null\"]}},\"required\":[\"kind\",\"text\",\"evidenceIds\",\"proposalId\"],\"additionalProperties\":false}";
    private const string ReadOnlyAnswerSchemaV2 = """{"type":"object","properties":{"kind":{"type":"string","enum":["answer","clarification","unsupported"]},"text":{"type":"string"},"evidenceIds":{"type":"array","items":{"type":"string"}},"proposalId":{"type":"null"}},"required":["kind","text","evidenceIds","proposalId"],"additionalProperties":false}""";

    internal static LlmToolDefinition ReadOnlyAnswer(string culture) =>
        new("assistant_answer", AssistantTexts.Prompt("Prompt.TerminalExternalAnswerDescription", culture), ReadOnlyAnswerSchemaV2);
    public async Task<Result<AiAssistantExecutionContextResponse>> PrepareAsync(AiAssistantClaimResponse claim, CancellationToken cancellationToken)
    {
        var turn = await reader.FindTurnAsync(claim.TurnId, cancellationToken);
        if (turn is null || turn.OwnerUserId != claim.OwnerUserId || turn.Fence != claim.Fence || turn.State != AiAssistantTurnState.Running)
            return AiAssistantErrors.FenceRejected;
        var profile = AiAssistantChannelPolicy.Read(turn.ExecutionProfileJson);
        // A seal it does not understand is its own failure, never lost permissions that invite deleting a sound conversation (I4).
        if (profile.IsFailure) return profile.Error;
        if (!AiAssistantChannelPolicy.Matches(profile.Value, claim.OwnerUserId, turn.ChannelId, turn.Culture, turn.TimeZoneId))
            return AiAssistantErrors.ContentBlocked;
        var actor = await guard.AuthorizeCapturedAsync(profile.Value.ChannelContext, cancellationToken);
        if (actor.IsFailure) return actor.Error;
        if (!await guard.CanReadAsync(claim.OwnerUserId, turn.RequiredPermissions, cancellationToken)) return AiAssistantErrors.ContentBlocked;
        if (turn.ContentExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime || turn.ProtectedQuestion is null) return AiAssistantErrors.Expired;
        var connection = await connections.FindAsync(cancellationToken);
        if (connection.TurnRevision != turn.ConnectionRevision || connection.Provider != turn.Provider ||
            profile.Value.Purpose == AiAssistantPurpose.Interpret && connection.Model != turn.Model) return AiAssistantErrors.ConnectionChanged;
        if (!connection.Enabled || connection.ProtectedApiKey is null || !guard.IsProfileQualified(profile.Value, connection) ||
            guard.Model(profile.Value, connection) != turn.Model) return AiAssistantErrors.Unavailable;
        // The catalog is decided again for the kind of file sealed with it, without decrypting the file; a kind sealed without a file is
        // an invalid seal, as in the dispatch guard.
        var file = AiAssistantAttachmentPolicy.Sealed(profile.Value, turn.AttachmentKey);
        if (file is null) return AiAssistantErrors.ContentBlocked;
        Result<AiAssistantCapabilityCatalogResponse> offered = AiAssistantChannelPolicy.IsTechnical(profile.Value.Purpose)
            ? new AiAssistantCapabilityCatalogResponse([], [], profile.Value.ChannelContext.RequiredPermissions)
            : await capabilities.BuildAsync(profile.Value.ChannelContext, file.Value, cancellationToken);
        if (offered.IsFailure) return offered.Error;
        if (offered.Value.Capabilities.Count != profile.Value.ChannelContext.AllowedCapabilities.Count ||
            offered.Value.Preloaded.Count != (profile.Value.ChannelContext.PreloadedCapabilities?.Count ?? 0)) return AiAssistantErrors.ContentBlocked;
        var credential = credentialPolicy.Reveal(connection.Scope, connection.ProtectedApiKey);
        // I7, review: a key that became unreadable after acceptance closes the turn as unavailable, a text the person can act on; the one
        // that sends to «Reemplazar clave» is for the models catalog and the connection test.
        if (credential.IsFailure) return AiAssistantErrors.Unavailable;
        var question = responsePolicy.Reveal(turn, "question", turn.ProtectedQuestion);
        if (question is null) return AiAssistantErrors.ContentUnavailable;
        if (turn.ProtectedTranscript is { } protectedTranscript)
        {
            var transcript = responsePolicy.Reveal(turn, "transcript", protectedTranscript);
            if (transcript is null) return AiAssistantErrors.ContentUnavailable;
            question = AiAssistantAudioPolicy.Spoken(question, transcript);
        }
        if (profile.Value.Purpose == AiAssistantPurpose.NormalizeAudio)
        {
            try
            {
                var audio = JsonSerializer.Deserialize<ArquitecturaBase.Application.Models.Assistant.AssistantAudioInput>(question, AiAssistantResponsePolicy.JsonOptions);
                var qualified = guard.AudioProfile(profile.Value, connection);
                if (audio is null || AiAssistantAudioPolicy.Validate(audio) is not null || qualified is null || audio.Size > qualified.MaximumAudioBytes ||
                    !qualified.ContentTypes.Contains(AiAssistantAudioPolicy.MediaType(audio), StringComparer.Ordinal)) return AiAssistantErrors.ContentUnavailable;
                if (audio.ExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime || turn.ContentExpiresAtUtc > audio.ExpiresAtUtc) return AiAssistantErrors.Expired;
                var normalized = new LlmConversationRequest(turn.Provider, turn.Model, credential.Value, "", [], [], [], null,
                    0, limits.ProviderResponseBytes, limits.ContinuationBytes) { Audio = audio, AudioMaximumBytes = qualified.MaximumAudioBytes };
                return new AiAssistantExecutionContextResponse(claim, turn, normalized, [], [], 0, 0) { ExecutionProfile = profile.Value };
            }
            catch (JsonException) { return AiAssistantErrors.ContentUnavailable; }
        }
        // ReadDocument: only the sealed instructions in the turn's culture and the private document, without history, capabilities or
        // terminals; the profile sealed at acceptance still has to read this document.
        if (profile.Value.Purpose == AiAssistantPurpose.ReadDocument)
        {
            var document = AiAssistantDocumentPolicy.ReadDescriptor(question);
            var qualified = guard.DocumentProfile(profile.Value, connection);
            if (document is null || qualified is null || !AiAssistantDocumentPolicy.Fits(document, qualified)) return AiAssistantErrors.ContentUnavailable;
            if (document.ExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime || turn.ContentExpiresAtUtc > document.ExpiresAtUtc) return AiAssistantErrors.Expired;
            var reading = new LlmConversationRequest(turn.Provider, turn.Model, credential.Value, AssistantTexts.Prompt("Prompt.DocumentReadV1", turn.Culture),
                [], [], [], null, limits.DocumentOutputTokens, limits.ProviderResponseBytes, limits.ContinuationBytes)
                { Document = document, DocumentMaximumBytes = qualified.MaximumDocumentBytes, LowReasoningEffort = qualified.SupportsReasoningEffort };
            return new AiAssistantExecutionContextResponse(claim, turn, reading, [], [], 0, 0) { ExecutionProfile = profile.Value };
        }
        // The conversation's file, a spreadsheet or a document, goes as data at the end of the current message: outside the history's
        // characters, inside the context budget. It has to be the kind its catalog was decided for.
        StructuredSpreadsheet? spreadsheet = null;
        StructuredDocument? attachedDocument = null;
        if (turn.AttachmentKey is not null)
        {
            var sealedAttachments = await reader.ListProtectedAttachmentsAsync(turn.OwnerUserId, [turn.Id], cancellationToken);
            var attachment = sealedAttachments.TryGetValue(turn.Id, out var protectedAttachment)
                ? AiAssistantAttachmentPolicy.Read(responsePolicy.Reveal(turn, AiAssistantAttachmentPolicy.Purpose, protectedAttachment)) : null;
            if (attachment is null || attachment.Kind != file) return AiAssistantErrors.ContentUnavailable;
            (spreadsheet, attachedDocument) = (attachment.Spreadsheet, attachment.Document);
            question = AiAssistantAttachmentPolicy.Message(question, attachment, turn.Culture);
        }
        var page = await reader.ListTurnsAsync(claim.OwnerUserId, claim.ConversationId,
            new ListAiAssistantTurnsRequest { PageSize = limits.HistoryTurns + 1, Sort = "-ordinal" }, cancellationToken);
        var expiredThroughOrdinal = page.Items.Where(t => t.Ordinal < turn.Ordinal &&
            (t.ContentExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime || t.ProtectedQuestion is null)).Select(t => t.Ordinal).DefaultIfEmpty(0).Max();
        IReadOnlyList<AssistantExternalToolOffer> externalTools = profile.Value.ExternalTools is { Count: > 0 } approved
            ? await capabilities.ListExternalToolsAsync(profile.Value.ChannelContext, offered.Value, approved, cancellationToken) : [];
        AssistantExternalToolOffer? followUp = null;
        var history = new List<AiAssistantTurnResponse>();
        var privateTurns = new HashSet<Guid>();
        // A channel conversation has earlier turns only when a message continued its previous operation. Of their spreadsheets, only
        // the one of the turn that brought each comes, to name it when it came without text.
        var earlier = await AiAssistantAttachmentPolicy.WithOwnAttachmentsAsync(reader, claim.OwnerUserId,
            [.. page.Items.Where(t => t.Ordinal < turn.Ordinal && t.Ordinal > expiredThroughOrdinal && t.State == AiAssistantTurnState.Completed)], cancellationToken);
        foreach (var previous in earlier)
        {
            // Only a contiguous exchange on the same still-authorized local publication can carry its natural answers forward.
            var external = UsedExternalTool(previous);
            if (external)
            {
                if (history.Count > 0 && followUp is null) continue;
                var source = SamePublication(previous, externalTools);
                if (source is null || followUp is not null && !SameSource(followUp, source) ||
                    !await guard.CanReadAsync(claim.OwnerUserId, previous.RequiredPermissions, cancellationToken)) break;
                followUp = source;
            }
            else if (followUp is not null) break;
            var mapped = responsePolicy.MapReadable(previous, true, limits.PollingAfterSeconds);
            // I8: a turn that cannot be decrypted is skipped as if it had expired: neither it nor the older history goes (newest first),
            // and the response policy logs its id. Anything else that does not read fails the turn, as before (I8, review).
            if (mapped.IsFailure) return mapped.Error;
            if (mapped.Value.ContentAccess == AiAssistantResponsePolicy.UnavailableAccess) break;
            if (mapped.Value.ContentAccess == "allowed" && (mapped.Value.Answer is not null || mapped.Value.ObservedProposal is not null))
            {
                if (external && (mapped.Value.InheritedPrivateContext != false || mapped.Value.ObservedProposal is not null)) break;
                history.Add(mapped.Value);
                if (!external && UsedPrivateContext(previous, mapped.Value)) privateTurns.Add(previous.Id);
            }
        }
        var includedTurns = new HashSet<Guid>();
        var historyMessages = AiAssistantHistoryPolicy.Messages(history, limits.HistoryCharacters, turn.Culture, includedTurns);
        if (historyMessages.IsFailure) return historyMessages.Error;
        var inheritedPrivateContext = privateTurns.Overlaps(includedTurns);
        var messages = historyMessages.Value.ToList();
        // The message's time goes at the very end, after any file, so the instructions and what precedes it stay the same between turns.
        // A channel seals its original message's instant; Inicio uses the request's, with the zone of the profile (I15).
        if ((profile.Value.OccurredAtUtc ?? (turn.ChannelId == "home" ? turn.SubmittedAtUtc : null)) is { } occurredAtUtc)
            question += "\n\n" + string.Format(CultureInfo.InvariantCulture, AssistantTexts.Prompt("Prompt.SourceTime", turn.Culture),
                occurredAtUtc.ToString("O", CultureInfo.InvariantCulture), turn.TimeZoneId);
        messages.Add(new("user", question));
        const string proposalSchema = "{\"type\":\"object\",\"properties\":{\"proposalId\":{\"type\":\"string\"}},\"required\":[\"proposalId\"],\"additionalProperties\":false}";
        const string proposalsSchema = "{\"type\":\"object\",\"properties\":{\"proposalIds\":{\"type\":\"array\",\"items\":{\"type\":\"string\"},\"minItems\":1,\"maxItems\":3}},\"required\":[\"proposalIds\"],\"additionalProperties\":false}";
        var tools = offered.Value.Capabilities.Where(definition => !definition.ExternalToolFamily)
            .Select(d => new LlmToolDefinition(d.Id, d.Description, d.InputSchemaJson)).ToList();
        foreach (var terminal in offered.Value.Terminals)
            tools.Add(terminal switch
            {
                { Id: "assistant_answer", Version: 2 } => new("assistant_answer", AssistantTexts.Prompt("Prompt.TerminalAnswerV2Description", turn.Culture), AnswerSchemaV2),
                { Id: "assistant_answer" } => new("assistant_answer", AssistantTexts.Prompt("Prompt.TerminalAnswerDescription", turn.Culture), AnswerSchema),
                { Id: "assistant_proposal", Version: 2 } => new("assistant_proposal", AssistantTexts.Prompt("Prompt.TerminalProposalV2Description", turn.Culture), proposalsSchema),
                _ => new("assistant_proposal", AssistantTexts.Prompt("Prompt.TerminalProposalDescription", turn.Culture), proposalSchema),
            });
        var system = AssistantTexts.Prompt(profile.Value.InstructionsId != "home-system" ? "Prompt.CapabilitiesV1"
            : profile.Value.InstructionsVersion == AiAssistantChannelPolicy.HomeInstructionsVersion ? "Prompt.SystemV2" : "Prompt.SystemV1", turn.Culture);
        if (inheritedPrivateContext) externalTools = [];
        if (followUp is not null && includedTurns.Count > 0)
        {
            externalTools = [.. externalTools.Where(offer => SameSource(followUp, offer))];
            tools.Clear();
            tools.Add(ReadOnlyAnswer(turn.Culture));
        }
        if (tools.Any(t => t.Name == AssistantReadProposal.Reference.Id))
            system += "\n\n" + AssistantTexts.Prompt("Prompt.PersonalReads", turn.Culture);
        if (externalTools.Count > 0)
        {
            tools.AddRange(externalTools.Select(offer => new LlmToolDefinition(offer.Name, offer.Description, offer.InputSchemaJson)
                { ValidatedByOwner = true }));
            system += "\n\n" + AssistantTexts.Prompt("Prompt.ExternalToolResults", turn.Culture);
        }
        var request = new LlmConversationRequest(turn.Provider, turn.Model, credential.Value, system, messages, tools, [], null,
            limits.OutputTokens, limits.ProviderResponseBytes, limits.ContinuationBytes);
        if (RequestBytes(request) > limits.ContextBytes) return AiAssistantErrors.LimitExceeded;
        return new AiAssistantExecutionContextResponse(claim, turn, request, [], [], 0, 0)
            { ExecutionProfile = profile.Value, Attachment = spreadsheet, Document = attachedDocument, ExternalTools = externalTools,
                InheritedPrivateContext = inheritedPrivateContext };
    }

    private bool UsedPrivateContext(AiAssistantTurnRow row, AiAssistantTurnResponse mapped) =>
        row.AttachmentKey is not null || mapped.ObservedProposal is not null ||
        // An older follow-up without the provenance flag may itself have seen private data that fell out of today's history window.
        (mapped.InheritedPrivateContext ?? row.Ordinal > 1) ||
        row.ToolResults.Any(tool => capabilities.Find(new(tool.ToolId, tool.Version)) is not
            { ReadsSensitiveInternalData: false, Kind: AssistantCapabilityKind.Read });

    internal static bool SameSource(AssistantExternalToolOffer current, AssistantExternalToolOffer next) =>
        next is { RequiresExclusiveCall: true, AllowsSameSourceReads: true } && current.Capability == next.Capability &&
        current.Selection == next.Selection && current.RequiredPermission == next.RequiredPermission;

    private static AssistantExternalToolOffer? SamePublication(AiAssistantTurnRow previous, IReadOnlyList<AssistantExternalToolOffer> offers)
    {
        if (previous.AttachmentKey is not null || previous.ChannelId != "home" ||
            AiAssistantChannelPolicy.Read(previous.ExecutionProfileJson) is not { IsSuccess: true } captured) return null;
        return offers.FirstOrDefault(offer => offer.RequiresExclusiveCall && offer.AllowsSameSourceReads &&
            captured.Value.ExternalTools?.Contains(AiAssistantCapabilityCatalogPolicy.Reserve(offer)) == true &&
            previous.ToolResults.All(t => t.ToolId == offer.Capability.Id && t.Version == offer.Capability.Version));
    }

    private bool UsedExternalTool(AiAssistantTurnRow previous)
    {
        var unknown = new HashSet<AssistantCapabilityReference>();
        foreach (var tool in previous.ToolResults)
        {
            AssistantCapabilityReference reference = new(tool.ToolId, tool.Version);
            if (capabilities.Find(reference) is { } definition)
            {
                if (definition.ExternalToolFamily) return true;
            }
            else unknown.Add(reference);
        }
        // Even if the owner was disabled or removed, its captured reference distinguishes the earlier external data.
        return unknown.Count > 0 && AiAssistantChannelPolicy.Read(previous.ExecutionProfileJson) is { IsSuccess: true } sealedTurn &&
            sealedTurn.Value.ExternalTools?.Any(item => unknown.Contains(item.Capability)) == true;
    }

    private static int RequestBytes(LlmConversationRequest request) => Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(
        new { request.Model, request.SystemPrompt, request.Messages, request.Tools, request.ToolResults, request.Continuation }, AiAssistantResponsePolicy.JsonOptions));
}
