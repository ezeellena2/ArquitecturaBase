using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Agent = ArquitecturaBase.Application.Modules.WhatsApp.Channels.WhatsAppAssistantAgentCapabilitySource;
using Turn = ArquitecturaBase.Application.Models.Assistant.AssistantConversationTurn;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantCapabilityPolicy(
    IWhatsAppAssistantAgentReader agents,
    IEnumerable<IAssistantCapabilitySource> sources,
    ISupportRequestChannel support,
    IPermissionService permissions)
{
    private IEnumerable<AssistantCapabilityDefinition> Definitions() => sources.SelectMany(source => source.Definitions);

    internal static bool AllowsPersonalRead(WhatsAppAssistantLimits? limits) =>
        limits?.AllowedActions.Contains(WhatsAppAssistantActionKind.DraftedReply) == true;

    public async Task<AssistantChannelContext> ForConversationAsync(AssistantChannelContext context, bool automatic,
        CancellationToken ct, bool spreadsheet = false)
    {
        var agent = await agents.FindMainAsync(ct);
        var extras = automatic && !spreadsheet;
        var request = extras ? await FindSupportAsync(context, agent, ct) : null;
        var query = extras && AllowsPersonalRead(agent?.Limits)
            && context.SubjectUserId is { } subject && await HasSourcesAsync(subject, ct);
        return ForTurn(context, automatic ? Turn.Person : Turn.Operator, agent is not null, request, query);
    }

    public async Task<AssistantChannelContext> ForTestAsync(AssistantChannelContext context, CancellationToken ct) =>
        ForTurn(context, Turn.Test, true, await FindSupportAsync(context, await agents.FindMainAsync(ct), ct));

    public AssistantChannelContext ForFile(AssistantChannelContext context, Turn turn, bool canLoadDocument = true)
    {
        // The original conversation already checked the person's support access. A spreadsheet never carries it.
        var request = turn is Turn.PhotoAlone or Turn.DocumentWithRequest ? OfferedSupport(context) : null;
        var withRequest = turn is Turn.DocumentWithRequest or Turn.SpreadsheetWithRequest;
        return ForTurn(context, turn, withRequest && WhatsAppAssistantAccessPolicy.WithSavedAgent(context), request,
            photoWithoutLoad: turn == Turn.PhotoAlone && request is not null && !canLoadDocument);
    }

    public AssistantChannelContext Focused(AssistantChannelContext context, Guid definitionId, bool spreadsheet) =>
        ForTurn(context with { FocusDefinitionId = definitionId }, spreadsheet ? Turn.SpreadsheetAlone : Turn.DocumentAlone);

    public AssistantChannelContext ForCapturedRecord(AssistantChannelContext context, Guid recordId) =>
        ForTurn(context with { SourceRecordId = recordId }, Turn.AfterCapture);

    // Conditions belong to the channel. Each owner supplies the exact versions and their relative places for this turn.
    public AssistantChannelContext ForTurn(AssistantChannelContext context, Turn turn, bool agent = false,
        AssistantCapabilityReference? request = null, bool query = false, bool photoWithoutLoad = false)
    {
        var definitions = Definitions().ToArray();
        var offered = from definition in definitions
                      from offer in definition.Conversation
                      where offer.Turn == turn
                      let reference = Reference(definition)
                      where Include(definition, reference)
                      orderby offer.Place
                      select reference;
        var allowed = offered.ToList();
        // Prepared work keeps its original sequence even after its owner is disabled. These are references only.
        var continuation = turn switch
        {
            Turn.AfterCapture => StructuredContinuation.Suggestions,
            Turn.SpreadsheetAlone or Turn.SpreadsheetWithRequest => StructuredContinuation.Spreadsheet,
            Turn.DocumentAlone when context.FocusDefinitionId is not null => StructuredContinuation.Document,
            _ => [],
        };
        if (continuation.Count > 0 && !definitions.Any(definition => continuation.Contains(Reference(definition))))
            allowed.AddRange(continuation);

        if (turn == Turn.DocumentWithRequest) return context with { AllowedCapabilities = allowed };
        return context with
        {
            AllowedCapabilities = allowed,
            PreloadedCapabilities = agent ? Preloads(turn, definitions) : null,
            AllowedTerminals = turn == Turn.SpreadsheetWithRequest ? context.AllowedTerminals
                : [new("assistant_proposal", agent && turn != Turn.Operator ? 2 : 1)],
        };

        bool Include(AssistantCapabilityDefinition definition, AssistantCapabilityReference reference)
        {
            if (definition.Role == AssistantCapabilityRole.SupportRequest) return reference == request;
            if (reference == AssistantReadProposal.Reference) return query;
            if (turn == Turn.PhotoAlone) return photoWithoutLoad == (reference.Id == WhatsAppAssistantCapabilitySource.NoReplyId);
            if (turn is Turn.DocumentWithRequest or Turn.SpreadsheetWithRequest &&
                definition.Conversation.Any(offer => offer.Turn == Turn.Person))
                return context.AllowedCapabilities.Contains(reference);
            if (definition.Role == AssistantCapabilityRole.RecordCandidates) return !agent;
            if (reference.Id is WhatsAppAssistantCapabilitySource.NoReplyId or WhatsAppAssistantCapabilitySource.OffersId) return !agent;
            if (reference.Id is Agent.ReplyId or Agent.DraftId or Agent.KnowledgeId) return agent;
            return true;
        }
    }

    private static AssistantCapabilityReference[] Preloads(Turn turn, IReadOnlyList<AssistantCapabilityDefinition> definitions)
    {
        var candidates = definitions.SingleOrDefault(definition => definition.Role == AssistantCapabilityRole.RecordCandidates
            && definition.Conversation.Count != 0);
        AssistantCapabilityReference[] middle = candidates is not null && turn != Turn.SpreadsheetWithRequest ? [Reference(candidates)] : [];
        return [new(Agent.AgentId, 2), .. middle, new(Agent.HistoryId, 1)];
    }

    private static AssistantCapabilityReference Reference(AssistantCapabilityDefinition definition) => new(definition.Id, definition.Version);

    // A sealed version can outlive its offer. An opaque continuation without an installed owner has no role.
    private AssistantCapabilityRole RoleOf(AssistantCapabilityReference reference) =>
        Definitions().SingleOrDefault(definition => definition.Id == reference.Id && definition.Version == reference.Version)?.Role
            ?? AssistantCapabilityRole.None;

    public bool HasRole(AssistantChannelContext context, AssistantCapabilityRole role) =>
        context.AllowedCapabilities.Any(reference => RoleOf(reference) == role);

    public bool LoadsSpreadsheetOnly(AssistantChannelContext context) =>
        context.AllowedCapabilities.Count == 2 && HasRole(context, AssistantCapabilityRole.DocumentCandidates)
            && HasRole(context, AssistantCapabilityRole.SpreadsheetRows);

    public bool LoadsDocumentOnly(AssistantChannelContext context)
    {
        var roles = context.AllowedCapabilities.Select(RoleOf).ToArray();
        return roles.Count(role => role == AssistantCapabilityRole.DocumentEntry) == 1
            && roles.All(role => role is AssistantCapabilityRole.DocumentEntry or AssistantCapabilityRole.DocumentCandidates
                or AssistantCapabilityRole.SupportRequest);
    }

    private AssistantCapabilityReference? OfferedSupport(AssistantChannelContext context) =>
        Definitions().Where(definition => definition.Role == AssistantCapabilityRole.SupportRequest)
            .Select(Reference).SingleOrDefault(context.AllowedCapabilities.Contains);

    public async Task<bool> OffersSupportAsync(AssistantChannelContext context, WhatsAppAssistantAgentRow agent, CancellationToken ct) =>
        await FindSupportAsync(context, agent, ct) is { } capability && context.AllowedCapabilities.Contains(capability);

    private async Task<AssistantCapabilityReference?> FindSupportAsync(AssistantChannelContext context, WhatsAppAssistantAgentRow? agent, CancellationToken ct) =>
        context.SubjectUserId is { } subject && WhatsAppAssistantSupportPolicy.HasActiveSupportCase(agent)
            && await support.FindAccessAsync(subject, ct) is { IsEnabled: true, CanRequest: true, ProposeCapability: { } capability } ? capability : null;

    private IAssistantPersonalReadSource? PersonalReadSource() => sources.OfType<IAssistantPersonalReadSource>().SingleOrDefault();

    public bool HasPersonalReadSource() => PersonalReadSource() is not null;

    public async Task<bool> CanReadPersonalAnswersAsync(Guid reader, CancellationToken ct) =>
        PersonalReadSource() is { } owner && await HasReadPermissionsAsync(owner, reader, ct);

    private async Task<bool> HasReadPermissionsAsync(IAssistantPersonalReadSource owner, Guid reader, CancellationToken ct)
    {
        var required = owner.Definitions.SingleOrDefault(definition =>
            Reference(definition) == AssistantReadProposal.Reference && definition.Kind == AssistantCapabilityKind.Proposal &&
            definition.RequiredPermissions.Actor.Count > 0)?.RequiredPermissions;
        if (required is null) return false;
        var granted = await permissions.GetPermissionsAsync(reader, ct);
        return required.Actor.Concat(required.Subject).All(granted.Contains);
    }

    public async Task<bool> HasSourcesAsync(Guid subject, CancellationToken ct) =>
        PersonalReadSource() is { } owner && await HasReadPermissionsAsync(owner, subject, ct)
            && (await owner.ListSourceCodesAsync(ct)).Count != 0;

    public async Task<bool> CanDeliverAsync(AssistantChannelContext context, AssistantReadProposal read, CancellationToken ct) =>
        PersonalReadSource() is { } owner && await owner.CanDeliverAsync(context, read, ct);

    public static AssistantChannelContext ForConversationalLoad(AssistantChannelContext context) => context with
    {
        PreloadedCapabilities = [WhatsAppAssistantAccessPolicy.LoadReading],
        AllowedCapabilities = [WhatsAppAssistantAccessPolicy.LoadProposal],
        AllowedTerminals = [new("assistant_proposal", 1)],
    };
}
