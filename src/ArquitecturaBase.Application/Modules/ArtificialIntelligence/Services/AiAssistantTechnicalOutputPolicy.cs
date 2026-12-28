using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

// What came back of an audio or of a document: the whole result or none. Whose it is stays with the service.
internal static class AiAssistantTechnicalOutputPolicy
{
    public static Result<AssistantNormalizedAudio> Audio(LlmConversationResponse response, AiAssistantLimits limits)
    {
        if (response.State != "normalizedAudio" || response.NormalizedAudio is not { } audio || response.DocumentReading is not null || response.ToolCalls.Count != 0 ||
            response.Continuation is not null || !AiAssistantAudioPolicy.Valid(audio, limits.QuestionCharacters)) return AiAssistantErrors.InvalidOutput;
        return audio;
    }

    // A reading is valid whole or it is not one: a refusal, an incomplete answer or any other output is InvalidOutput, never cut here.
    // Only its language is normalized before validating: a blank one is none and "es-AR" is "es".
    public static Result<StructuredDocumentReading> Document(LlmConversationResponse response, AiAssistantLimits limits)
    {
        if (response.State != LlmDocumentReadingResponse.Read || response.DocumentReading is not { } read || response.NormalizedAudio is not null ||
            response.ToolCalls.Count != 0 || response.Continuation is not null) return AiAssistantErrors.InvalidOutput;
        var reading = AiAssistantDocumentPolicy.Normalize(read);
        if (!AiAssistantDocumentPolicy.Valid(reading, limits.MaximumReadingCharacters)) return AiAssistantErrors.InvalidOutput;
        return reading;
    }
}
