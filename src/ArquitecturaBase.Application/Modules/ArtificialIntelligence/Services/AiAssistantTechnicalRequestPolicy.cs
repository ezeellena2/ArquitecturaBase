using System.Text.Json;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Resources;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using CheckedTurn = ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services.AiAssistantTurnCheckPolicy.CheckedTurn;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantTechnicalRequestPolicy(AiAssistantAccessGuard guard, AiAssistantLimits limits, TimeProvider timeProvider)
{
    // A technical purpose sends only its file, without history, capabilities or terminals.
    public Result<AiAssistantExecutionContextResponse> Prepare(AiAssistantClaimResponse claim, CheckedTurn verified) =>
        verified.Profile.Purpose == AiAssistantPurpose.NormalizeAudio ? PrepareAudio(claim, verified) : PrepareDocument(claim, verified);

    private Result<AiAssistantExecutionContextResponse> PrepareAudio(AiAssistantClaimResponse claim, CheckedTurn verified)
    {
        var (turn, profile, connection, _, _, apiKey, question) = verified;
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
    private Result<AiAssistantExecutionContextResponse> PrepareDocument(AiAssistantClaimResponse claim, CheckedTurn verified)
    {
        var (turn, profile, connection, _, _, apiKey, question) = verified;
        var document = AiAssistantDocumentPolicy.ReadDescriptor(question);
        var qualified = guard.DocumentProfile(profile, connection);
        if (document is null || qualified is null || !AiAssistantDocumentPolicy.Fits(document, qualified)) return AiAssistantErrors.ContentUnavailable;
        if (document.ExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime || turn.ContentExpiresAtUtc > document.ExpiresAtUtc) return AiAssistantErrors.Expired;
        var reading = new LlmConversationRequest(turn.Provider, turn.Model, apiKey, AssistantTexts.Prompt("Prompt.DocumentReadV1", turn.Culture),
            [], [], [], null, limits.DocumentOutputTokens, limits.ProviderResponseBytes, limits.ContinuationBytes)
            { Document = document, DocumentMaximumBytes = qualified.MaximumDocumentBytes, LowReasoningEffort = qualified.SupportsReasoningEffort };
        return new AiAssistantExecutionContextResponse(claim, turn, reading, [], [], 0, 0) { ExecutionProfile = profile };
    }
}
