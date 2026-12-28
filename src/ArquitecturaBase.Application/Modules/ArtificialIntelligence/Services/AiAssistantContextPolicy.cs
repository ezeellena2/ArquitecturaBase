using System.Globalization;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Resources;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantContextPolicy(AiAssistantTurnCheckPolicy checks, AiAssistantTechnicalRequestPolicy technical, AiAssistantHistoryReadPolicy histories,
    AiAssistantToolListPolicy toolLists, IAiAssistantReader reader, AiAssistantResponsePolicy responsePolicy, AiAssistantLimits limits)
{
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
        var list = await toolLists.ListAsync(turn, profile, offered, inheritedPrivateContext, cancellationToken);
        var request = new LlmConversationRequest(turn.Provider, turn.Model, apiKey, list.SystemPrompt, messages, list.Tools, [], null,
            limits.OutputTokens, limits.ProviderResponseBytes, limits.ContinuationBytes);
        if (RequestBytes(request) > limits.ContextBytes) return AiAssistantErrors.LimitExceeded;
        return new AiAssistantExecutionContextResponse(claim, turn, request, [], [], 0, 0)
            { ExecutionProfile = profile, Attachment = spreadsheet, Document = attachedDocument, ExternalTools = list.ExternalTools,
                InheritedPrivateContext = inheritedPrivateContext };
    }

    internal static int RequestBytes(LlmConversationRequest request) => Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(
        new { request.Model, request.SystemPrompt, request.Messages, request.Tools, request.ToolResults, request.Continuation }, AiAssistantResponsePolicy.JsonOptions));
}
