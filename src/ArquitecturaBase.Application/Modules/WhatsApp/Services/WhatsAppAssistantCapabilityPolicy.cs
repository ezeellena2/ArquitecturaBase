using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// The capabilities a WhatsApp context asks for: the agent's when one is saved, and what it asks of Formularios (the `forms.*`
/// capabilities) only while an installed owner declares it through the neutral port (B5). The engine rejects a whole context that names a
/// capability nobody declares, so without that module the conversation keeps its own capabilities and still gets answers. WhatsApp's own
/// capabilities are never filtered: a mistake there still fails.
/// </summary>
internal sealed class WhatsAppAssistantCapabilityPolicy(
    IWhatsAppAssistantAgentReader agents,
    IEnumerable<IAssistantCapabilitySource> sources,
    ISupportRequestChannel support)
{
    private const string FormsPrefix = "forms.";
    private HashSet<AssistantCapabilityReference>? declared;

    public IAssistantPersonalReadSource? PersonalReads =>
        sources.OfType<IAssistantPersonalReadSource>().SingleOrDefault();

    public AssistantPermissionRequirements? ReadPermissions => PersonalReads?.Definitions
        .SingleOrDefault(definition => definition.Id == AssistantReadProposal.Reference.Id &&
            definition.Version == AssistantReadProposal.Reference.Version && definition.Kind == AssistantCapabilityKind.Proposal &&
            definition.RequiredPermissions.Actor.Count > 0)?.RequiredPermissions;

    /// <summary>A conversation's context: with the agent's capabilities when one is saved, and only what is installed.</summary>
    public async Task<AssistantChannelContext> ForConversationAsync(
        AssistantChannelContext context,
        bool automatic,
        CancellationToken ct,
        bool spreadsheet = false)
    {
        var agent = await agents.FindMainAsync(ct);
        if (agent is not null) context = WhatsAppAssistantAccessPolicy.WithAgent(context, automatic);
        return Installed(automatic && !spreadsheet ? await WithSupportAsync(context, agent, ct) : context);
    }

    /// <summary>Probar (AS3): includes the support capability when the saved agent has an active support case and the subject may request support.</summary>
    public async Task<AssistantChannelContext> ForTestAsync(AssistantChannelContext context, CancellationToken ct)
    {
        return Installed(await WithSupportAsync(context, await agents.FindMainAsync(ct), ct));
    }

    /// <summary>
    /// AB-352: whether the person can make a support request in this turn: its context offers the function, and what decides to offer it
    /// (<see cref="FindSupportAsync"/>) still holds. The support case alone is not enough: the model also sees it for who cannot.
    /// </summary>
    public async Task<bool> OffersSupportAsync(AssistantChannelContext context, WhatsAppAssistantAgentRow agent, CancellationToken ct) =>
        await FindSupportAsync(context, agent, ct) is { } capability && context.AllowedCapabilities.Contains(capability);

    private async Task<AssistantChannelContext> WithSupportAsync(AssistantChannelContext context, WhatsAppAssistantAgentRow? agent, CancellationToken ct) =>
        await FindSupportAsync(context, agent, ct) is { } capability && !context.AllowedCapabilities.Contains(capability)
            ? context with { AllowedCapabilities = [.. context.AllowedCapabilities, capability] } : context;

    // The support case is active and this person may make a request: the capability that proposes it.
    private async Task<AssistantCapabilityReference?> FindSupportAsync(AssistantChannelContext context, WhatsAppAssistantAgentRow? agent, CancellationToken ct) =>
        context.SubjectUserId is { } subject && WhatsAppAssistantSupportPolicy.HasActiveSupportCase(agent)
            && await support.FindAccessAsync(subject, ct) is { IsEnabled: true, CanRequest: true, ProposeCapability: { } capability } ? capability : null;

    public AssistantChannelContext Installed(AssistantChannelContext context) => context with
    {
        AllowedCapabilities = context.AllowedCapabilities.Where(IsInstalled).ToArray(),
        PreloadedCapabilities = context.PreloadedCapabilities?.Where(IsInstalled).ToArray(),
    };

    private bool IsInstalled(AssistantCapabilityReference reference) =>
        !reference.Id.StartsWith(FormsPrefix, StringComparison.Ordinal)
        || (declared ??= sources.SelectMany(source => source.Definitions)
            .Select(definition => new AssistantCapabilityReference(definition.Id, definition.Version)).ToHashSet()).Contains(reference);
}
