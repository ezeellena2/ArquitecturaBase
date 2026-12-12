using ArquitecturaBase.Application.Models.Assistant;
using System.Text.Json.Serialization;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

/// <summary>Sealed at acceptance, never rebuilt from the worker's current configuration.</summary>
public sealed record AiAssistantExecutionProfileSnapshot(
    string ModelProfileId, int ModelProfileVersion, string InstructionsId, int InstructionsVersion,
    AssistantChannelContext ChannelContext)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public AiAssistantPurpose Purpose { get; init; }
    public DateTime? OccurredAtUtc { get; init; }
    /// <summary>The file the catalog was decided for, as a number; omitted without one, and in seals from before documents.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public AssistantAttachmentKind Attachment { get; init; }
    /// <summary>
    /// Home (Stage 3): the document reading the turn named, whose copy is then the turn's own file and not one it inherited; omitted
    /// otherwise, so seals without it keep their bytes.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? DocumentRequestId { get; init; }

    /// <summary>
    /// ADR 0046: the neutral text profile (<c>connection@1</c>) seals the connection it was accepted with: adapter, provider, model and
    /// revision, and whether tool calling was observed by a check of that revision. Omitted in seals of the older, listed profiles.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AiAssistantSealedConnection? Connection { get; init; }

    /// <summary>Only the approved selections and their actor permissions. Descriptions and schemas are read from the owner.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<AiAssistantExternalToolReservation>? ExternalTools { get; init; }
}

/// <summary>
/// ADR 0046: the provider by name, as stored; <see cref="Tools"/> is <c>observed</c> when a check of this same revision saw the model call a
/// tool and read its result, and <c>unknown</c> otherwise: nothing claims a capability nobody saw.
/// </summary>
public sealed record AiAssistantSealedConnection(string Adapter, string Provider, string Model, long Revision, string Tools);

public sealed record AiAssistantExternalToolReservation(AssistantCapabilityReference Capability, string Name, string RequiredPermission,
    string Selection)
{
    public override string ToString() => "AiAssistantExternalToolReservation { Content = [REDACTED] }";
}

/// <summary>Sealed as a number: Interpret is omitted. The technical purposes (audio and documents) have no capabilities, terminals or history.</summary>
public enum AiAssistantPurpose { Interpret = 0, NormalizeAudio = 1, ReadDocument = 2 }

public sealed record AiAssistantCapabilityCatalogResponse(
    IReadOnlyList<AssistantCapabilityDefinition> Capabilities, IReadOnlyList<AssistantTerminalReference> Terminals,
    AssistantPermissionRequirements RequiredPermissions)
{
    /// <summary>The reads the engine runs before the first step, in their order: never tools, outside the sixteen definitions.</summary>
    public IReadOnlyList<AssistantCapabilityDefinition> Preloaded { get; init; } = [];
}
