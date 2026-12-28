using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

// Whether the request of a channel is well formed, before anything is taken or read.
internal static class AiAssistantOperationRulesPolicy
{
    public static Error? Validate(AssistantOperationRequest request, AiAssistantLimits limits)
    {
        if (request.RequestId == Guid.Empty || !Enum.IsDefined(request.Context.InteractionMode) || request.Context.ChannelId == "home" ||
            request.OccurredAtUtc.Kind != DateTimeKind.Utc || request.ContentExpiresAtUtc.Kind != DateTimeKind.Utc ||
            request.ContentExpiresAtUtc <= request.OccurredAtUtc) return AiAssistantErrors.Invalid;
        if (request.PreviousRequestId is { } previous && (previous == Guid.Empty || previous == request.RequestId || request.Audio is not null ||
            request.Document is not null)) return AiAssistantErrors.Invalid;
        if (request.Document is { } document) return Document(request, document);
        // A file (a spreadsheet or a read document) goes with an interpretation, never with an audio to normalize, and lasts beyond its message.
        if (request.Attachment is { } attachment && (request.Audio is not null || attachment.ExpiresAtUtc <= request.OccurredAtUtc ||
            AiAssistantAttachmentPolicy.Validate(attachment) is not null)) return AiAssistantErrors.Invalid;
        if (request.Audio is { } audio) return Audio(request, audio);
        return Text(request, limits);
    }

    // A document is read alone, never with text, an audio, an attachment or tools, and its copy lasts beyond its message.
    private static Error? Document(AssistantOperationRequest request, AssistantDocumentInput document)
    {
        if (request.Text.Length != 0 || request.Audio is not null || request.Attachment is not null || request.Context.AllowedCapabilities.Count != 0 ||
            request.Context.AllowedTerminals.Count != 0 || document.ExpiresAtUtc <= request.OccurredAtUtc) return AiAssistantErrors.Invalid;
        return AiAssistantDocumentPolicy.Validate(document);
    }

    private static Error? Audio(AssistantOperationRequest request, AssistantAudioInput audio)
    {
        if (request.Text.Length != 0 || request.Context.AllowedCapabilities.Count != 0 || request.Context.AllowedTerminals.Count != 0 ||
            audio.ExpiresAtUtc <= request.OccurredAtUtc) return AiAssistantErrors.Invalid;
        return AiAssistantAudioPolicy.Validate(audio);
    }

    // An interpretation is written, except a file that answers its conversation («Cambiar algo» or a question): its message carries
    // the file.
    private static Error? Text(AssistantOperationRequest request, AiAssistantLimits limits)
    {
        if (string.IsNullOrWhiteSpace(request.Text) && (request.Attachment is null || request.PreviousRequestId is null) ||
            request.Text.Length > limits.QuestionCharacters ||
            request.Context.AllowedTerminals is not [{ Id: "assistant_proposal", Version: 1 or 2 }])
            return AiAssistantErrors.Invalid;
        return null;
    }
}
