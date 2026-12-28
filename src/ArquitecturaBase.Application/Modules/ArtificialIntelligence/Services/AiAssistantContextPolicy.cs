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

internal sealed class AiAssistantContextPolicy(AiAssistantTurnCheckPolicy checks, IAiAssistantReader reader, AiAssistantAccessGuard guard, AiAssistantResponsePolicy responsePolicy, AiAssistantCapabilityCatalogPolicy capabilities, AiAssistantLimits limits, TimeProvider timeProvider)
{
    private const string AnswerSchema = "{\"type\":\"object\",\"properties\":{\"kind\":{\"type\":\"string\",\"enum\":[\"answer\",\"clarification\",\"unsupported\"]},\"text\":{\"type\":\"string\"},\"evidenceIds\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}},\"required\":[\"kind\",\"text\",\"evidenceIds\"],\"additionalProperties\":false}";
    private const string AnswerSchemaV2 = "{\"type\":\"object\",\"properties\":{\"kind\":{\"type\":\"string\",\"enum\":[\"answer\",\"clarification\",\"unsupported\",\"proposal\"]},\"text\":{\"type\":\"string\"},\"evidenceIds\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}},\"proposalId\":{\"type\":[\"string\",\"null\"]}},\"required\":[\"kind\",\"text\",\"evidenceIds\",\"proposalId\"],\"additionalProperties\":false}";
    private const string ReadOnlyAnswerSchemaV2 = """{"type":"object","properties":{"kind":{"type":"string","enum":["answer","clarification","unsupported"]},"text":{"type":"string"},"evidenceIds":{"type":"array","items":{"type":"string"}},"proposalId":{"type":"null"}},"required":["kind","text","evidenceIds","proposalId"],"additionalProperties":false}""";

    internal static LlmToolDefinition ReadOnlyAnswer(LlmToolDefinition tool, string culture) =>
        tool with { Description = AssistantTexts.Prompt("Prompt.TerminalExternalAnswerDescription", culture), ParametersJson = ReadOnlyAnswerSchemaV2 };
    public async Task<Result<AiAssistantExecutionContextResponse>> PrepareAsync(AiAssistantClaimResponse claim, CancellationToken cancellationToken)
    {
        var verified = await checks.CheckAsync(claim, cancellationToken);
        if (verified.IsFailure) return verified.Error;
        var (turn, profile, connection, file, offered, apiKey, question) = verified.Value;
        if (profile.Purpose == AiAssistantPurpose.NormalizeAudio)
        {
            try
            {
                var audio = JsonSerializer.Deserialize<ArquitecturaBase.Application.Models.Assistant.AssistantAudioInput>(question, AiAssistantResponsePolicy.JsonOptions);
                var qualified = guard.AudioProfile(profile, connection);
                if (audio is null || AiAssistantAudioPolicy.Validate(audio) is not null || qualified is null || audio.Size > qualified.MaximumAudioBytes ||
                    !qualified.ContentTypes.Contains(AiAssistantAudioPolicy.MediaType(audio), StringComparer.Ordinal)) return AiAssistantErrors.ContentUnavailable;
                if (audio.ExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime || turn.ContentExpiresAtUtc > audio.ExpiresAtUtc) return AiAssistantErrors.Expired;
                var normalized = new LlmConversationRequest(turn.Provider, turn.Model, apiKey, "", [], [], [], null,
                    0, limits.ProviderResponseBytes, limits.ContinuationBytes) { Audio = audio, AudioMaximumBytes = qualified.MaximumAudioBytes };
                return new AiAssistantExecutionContextResponse(claim, turn, normalized, [], [], 0, 0) { ExecutionProfile = profile };
            }
            catch (JsonException) { return AiAssistantErrors.ContentUnavailable; }
        }
        // ReadDocument: only the sealed instructions in the turn's culture and the private document, without history, capabilities or
        // terminals; the profile sealed at acceptance still has to read this document.
        if (profile.Purpose == AiAssistantPurpose.ReadDocument)
        {
            var document = AiAssistantDocumentPolicy.ReadDescriptor(question);
            var qualified = guard.DocumentProfile(profile, connection);
            if (document is null || qualified is null || !AiAssistantDocumentPolicy.Fits(document, qualified)) return AiAssistantErrors.ContentUnavailable;
            if (document.ExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime || turn.ContentExpiresAtUtc > document.ExpiresAtUtc) return AiAssistantErrors.Expired;
            var reading = new LlmConversationRequest(turn.Provider, turn.Model, apiKey, AssistantTexts.Prompt("Prompt.DocumentReadV1", turn.Culture),
                [], [], [], null, limits.DocumentOutputTokens, limits.ProviderResponseBytes, limits.ContinuationBytes)
                { Document = document, DocumentMaximumBytes = qualified.MaximumDocumentBytes, LowReasoningEffort = qualified.SupportsReasoningEffort };
            return new AiAssistantExecutionContextResponse(claim, turn, reading, [], [], 0, 0) { ExecutionProfile = profile };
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
        var history = new List<AiAssistantTurnResponse>();
        var privateTurns = new HashSet<Guid>();
        // A channel conversation has earlier turns only when a message continued its previous operation. Of their spreadsheets, only
        // the one of the turn that brought each comes, to name it when it came without text.
        var earlier = await AiAssistantAttachmentPolicy.WithOwnAttachmentsAsync(reader, claim.OwnerUserId,
            [.. page.Items.Where(t => t.Ordinal < turn.Ordinal && t.Ordinal > expiredThroughOrdinal && t.State == AiAssistantTurnState.Completed)], cancellationToken);
        foreach (var previous in earlier)
        {
            // The person may read the published answer, but future provider steps must not inherit external data as instructions or draft inputs.
            if (UsedExternalTool(previous)) continue;
            var mapped = responsePolicy.MapReadable(previous, true, limits.PollingAfterSeconds);
            // I8: a turn that cannot be decrypted is skipped as if it had expired: neither it nor the older history goes (newest first),
            // and the response policy logs its id. Anything else that does not read fails the turn, as before (I8, review).
            if (mapped.IsFailure) return mapped.Error;
            if (mapped.Value.ContentAccess == AiAssistantResponsePolicy.UnavailableAccess) break;
            if (mapped.Value.ContentAccess == "allowed" && (mapped.Value.Answer is not null || mapped.Value.ObservedProposal is not null))
            {
                // A follow-up may use the question, never the previous answer, rows or receipt.
                if (previous.ToolResults.Any(t => t.ToolId == AssistantReadProposal.Reference.Id))
                {
                    if (!await guard.CanReadAsync(claim.OwnerUserId, previous.RequiredPermissions, cancellationToken)) break;
                    history.Add(mapped.Value with
                    {
                        ObservedProposal = null, ObservedProposals = [],
                        Answer = new AiAssistantAnswer("answer", "[business_query]", []),
                    });
                }
                else history.Add(mapped.Value);
                if (UsedPrivateContext(previous, mapped.Value)) privateTurns.Add(previous.Id);
            }
        }
        var includedTurns = new HashSet<Guid>();
        var historyMessages = AiAssistantHistoryPolicy.Messages(history, limits.HistoryCharacters, turn.Culture, includedTurns);
        if (historyMessages.IsFailure) return historyMessages.Error;
        var inheritedPrivateContext = privateTurns.Overlaps(includedTurns);
        var messages = historyMessages.Value.ToList();
        // The message's time goes at the very end, after any file, so the instructions and what precedes it stay the same between turns.
        // A channel seals its original message's instant; Inicio uses the request's, with the zone of the profile (I15).
        if ((profile.OccurredAtUtc ?? (turn.ChannelId == "home" ? turn.SubmittedAtUtc : null)) is { } occurredAtUtc)
            question += "\n\n" + string.Format(CultureInfo.InvariantCulture, AssistantTexts.Prompt("Prompt.SourceTime", turn.Culture),
                occurredAtUtc.ToString("O", CultureInfo.InvariantCulture), turn.TimeZoneId);
        messages.Add(new("user", question));
        const string proposalSchema = "{\"type\":\"object\",\"properties\":{\"proposalId\":{\"type\":\"string\"}},\"required\":[\"proposalId\"],\"additionalProperties\":false}";
        const string proposalsSchema = "{\"type\":\"object\",\"properties\":{\"proposalIds\":{\"type\":\"array\",\"items\":{\"type\":\"string\"},\"minItems\":1,\"maxItems\":3}},\"required\":[\"proposalIds\"],\"additionalProperties\":false}";
        var tools = offered.Capabilities.Where(definition => !definition.ExternalToolFamily)
            .Select(d => new LlmToolDefinition(d.Id, d.Description, d.InputSchemaJson)).ToList();
        foreach (var terminal in offered.Terminals)
            tools.Add(terminal switch
            {
                { Id: "assistant_answer", Version: 2 } => new("assistant_answer", AssistantTexts.Prompt("Prompt.TerminalAnswerV2Description", turn.Culture), AnswerSchemaV2),
                { Id: "assistant_answer" } => new("assistant_answer", AssistantTexts.Prompt("Prompt.TerminalAnswerDescription", turn.Culture), AnswerSchema),
                { Id: "assistant_proposal", Version: 2 } => new("assistant_proposal", AssistantTexts.Prompt("Prompt.TerminalProposalV2Description", turn.Culture), proposalsSchema),
                _ => new("assistant_proposal", AssistantTexts.Prompt("Prompt.TerminalProposalDescription", turn.Culture), proposalSchema),
            });
        var system = AssistantTexts.Prompt(profile.InstructionsId != "home-system" ? "Prompt.CapabilitiesV1"
            : profile.InstructionsVersion == AiAssistantChannelPolicy.HomeInstructionsVersion ? "Prompt.SystemV2" : "Prompt.SystemV1", turn.Culture);
        // Internal follow-ups keep their history, but a model that sees private prior data cannot issue an external call.
        IReadOnlyList<AssistantExternalToolOffer> externalTools = !inheritedPrivateContext && profile.ExternalTools is { Count: > 0 } approved
            ? await capabilities.ListExternalToolsAsync(profile.ChannelContext, offered, approved, cancellationToken) : [];
        if (externalTools.Count > 0)
        {
            tools.AddRange(externalTools.Select(offer => new LlmToolDefinition(offer.Name, offer.Description, offer.InputSchemaJson)
                { ValidatedByOwner = true }));
            system += "\n\n" + AssistantTexts.Prompt("Prompt.ExternalToolResults", turn.Culture);
        }
        if (tools.Any(tool => tool.Name == AssistantReadProposal.Reference.Id))
            system += "\n\n" + AssistantTexts.Prompt("Prompt.BusinessQuery", turn.Culture);
        var request = new LlmConversationRequest(turn.Provider, turn.Model, apiKey, system, messages, tools, [], null,
            limits.OutputTokens, limits.ProviderResponseBytes, limits.ContinuationBytes);
        if (RequestBytes(request) > limits.ContextBytes) return AiAssistantErrors.LimitExceeded;
        return new AiAssistantExecutionContextResponse(claim, turn, request, [], [], 0, 0)
            { ExecutionProfile = profile, Attachment = spreadsheet, Document = attachedDocument, ExternalTools = externalTools,
                InheritedPrivateContext = inheritedPrivateContext };
    }

    private bool UsedPrivateContext(AiAssistantTurnRow row, AiAssistantTurnResponse mapped) =>
        row.AttachmentKey is not null || mapped.ObservedProposal is not null ||
        // An older follow-up without the provenance flag may itself have seen private data that fell out of today's history window.
        (mapped.InheritedPrivateContext ?? row.Ordinal > 1) ||
        row.ToolResults.Any(tool => capabilities.Find(new(tool.ToolId, tool.Version)) is not
            { ReadsSensitiveInternalData: false, Kind: AssistantCapabilityKind.Read });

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

    internal static int RequestBytes(LlmConversationRequest request) => Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(
        new { request.Model, request.SystemPrompt, request.Messages, request.Tools, request.ToolResults, request.Continuation }, AiAssistantResponsePolicy.JsonOptions));
}
