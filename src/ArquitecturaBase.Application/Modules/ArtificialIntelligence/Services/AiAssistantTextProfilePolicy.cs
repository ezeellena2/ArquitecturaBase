using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

/// <summary>
/// ADR 0046: the text model is the one the installation chose, with no list or qualification. A turn seals the neutral profile
/// <c>connection@1</c> with the saved connection; before each step the seal has to match the connection as it is now. The listed profiles of
/// before (<c>ModelProfiles</c>) only finish the turns sealed with them while an installation still declares them.
/// </summary>
internal sealed class AiAssistantTextProfilePolicy(IReadOnlyCollection<AiAssistantModelProfile> legacyProfiles, AiAssistantLimits limits,
    IAiConnectionCheckReader checks)
{
    public const string ProfileId = "connection";
    public const int ProfileVersion = 1;
    public const string ToolsObserved = "observed";
    public const string ToolsUnknown = "unknown";

    /// <summary>The protocol each provider is spoken with; a seal from another adapter does not continue.</summary>
    public static string Adapter(AiProvider provider) => provider switch
    {
        AiProvider.OpenAI => "openai-responses",
        AiProvider.Anthropic => "anthropic-messages",
        AiProvider.Gemini => "gemini-generate-content",
        AiProvider.DeepSeek or AiProvider.AlibabaModelStudio or AiProvider.OpenAICompatible or AiProvider.OpenRouter => "chat-completions",
        _ => "",
    };

    /// <summary>Whether the saved connection can take a text turn: a provider this version knows and a model.</summary>
    public static bool Serves(AiConnectionRow connection) =>
        AiProviders.IsSupported(connection.Provider) && !string.IsNullOrWhiteSpace(connection.Model);

    public async Task<AiAssistantSealedConnection> SealAsync(AiConnectionRow connection, CancellationToken cancellationToken)
    {
        var check = await checks.FindLatestAsync(connection.Revision, cancellationToken);
        var observed = check is { State: AiConnectionCheckState.Passed } && check.Provider == connection.Provider && check.Model == connection.Model;
        return new(Adapter(connection.Provider), connection.Provider.ToString(), connection.Model, connection.TurnRevision,
            observed ? ToolsObserved : ToolsUnknown);
    }

    /// <summary>Whether a sealed text turn may still take a step with the connection as it is now.</summary>
    public bool Matches(AiAssistantExecutionProfileSnapshot snapshot, AiConnectionRow connection, Func<AssistantCapabilityReference, bool> draftsText)
    {
        if (snapshot.ModelProfileId == ProfileId)
            return snapshot.ModelProfileVersion == ProfileVersion && snapshot.Connection is { } sealedConnection && Serves(connection)
                && sealedConnection.Provider == connection.Provider.ToString() && sealedConnection.Model == connection.Model
                && sealedConnection.Revision == connection.TurnRevision && sealedConnection.Adapter == Adapter(connection.Provider);
        // A turn accepted with a listed profile before ADR 0046 finishes only with that profile still declared, as it did.
        return legacyProfiles.Any(p => p.Id == snapshot.ModelProfileId && p.Version == snapshot.ModelProfileVersion && p.Provider == connection.Provider &&
            p.Model == connection.Model && p.SupportsTools && p.SupportsTerminalAnswer && p.ContextBytes >= limits.ContextBytes &&
            (p.QualifiedToDraft || !snapshot.ChannelContext.AllowedCapabilities.Any(draftsText)));
    }
}
