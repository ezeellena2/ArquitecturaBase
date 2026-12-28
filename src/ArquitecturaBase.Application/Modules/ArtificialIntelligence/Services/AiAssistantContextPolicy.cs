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

internal sealed class AiAssistantContextPolicy(AiAssistantTurnCheckPolicy checks, AiAssistantTechnicalRequestPolicy technical, AiAssistantHistoryReadPolicy histories, IAiAssistantReader reader, AiAssistantResponsePolicy responsePolicy, AiAssistantCapabilityCatalogPolicy capabilities, AiAssistantLimits limits)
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
        var (turn, profile, _, file, offered, apiKey, question) = verified.Value;
        if (AiAssistantChannelPolicy.IsTechnical(profile.Purpose)) return technical.Prepare(claim, verified.Value);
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
        var history = await histories.ReadAsync(claim, turn, cancellationToken);
        if (history.IsFailure) return history.Error;
        var inheritedPrivateContext = history.Value.InheritedPrivateContext;
        var messages = history.Value.Messages.ToList();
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

    internal static int RequestBytes(LlmConversationRequest request) => Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(
        new { request.Model, request.SystemPrompt, request.Messages, request.Tools, request.ToolResults, request.Continuation }, AiAssistantResponsePolicy.JsonOptions));
}
