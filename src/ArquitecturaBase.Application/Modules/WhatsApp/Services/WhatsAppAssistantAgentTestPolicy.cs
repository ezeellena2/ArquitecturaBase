using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// Probar (AS3): the context of a test, rebuilt the same way to start it and to read it, and what a conversation would get from its
/// proposals, checked like a conversation checks them (without spending its daily limit).
/// </summary>
internal sealed class WhatsAppAssistantAgentTestPolicy(IWhatsAppFormRecipientReader recipients, ISystemSettingsReader settings, IStructuredFormSource forms,
    IStructuredRecordSource records, WhatsAppAssistantCapabilityPolicy capabilities, ISupportRequestChannel support,
    WhatsAppAssistantCannotHelpPolicy cannotHelp)
{
    public const string ChannelId = "whatsapp-assistant-test";

    // As in a conversation with the agent: the engine preloads the agent, the form candidates and the history, and the test closes on
    // up to three proposals.
    private static readonly AssistantCapabilityReference[] Preloaded =
    [
        new(WhatsAppAssistantAgentCapabilitySource.AgentId, 1), new("forms.assistant-candidates", 1), new(WhatsAppAssistantAgentCapabilitySource.HistoryId, 1),
    ];

    private static readonly AssistantCapabilityReference[] Capabilities =
    [
        new(WhatsAppAssistantAgentCapabilitySource.KnowledgeId, 1), new("forms.propose-registration", 1), new("forms.clarify-registration", 1),
        new(WhatsAppAssistantAgentCapabilitySource.ReplyId, 1), new(WhatsAppAssistantAgentCapabilitySource.DraftId, 1),
    ];

    /// <summary>
    /// The tester is the Actor and the chosen account the Subject; the conversation is that account's chat. The model reads its real
    /// history, so the engine also asks the tester to read WhatsApp chats (H4).
    /// </summary>
    public async Task<Result<AssistantChannelContext>> ContextAsync(Guid actorUserId, Guid contactId, CancellationToken ct)
    {
        var recipient = await recipients.FindAsync(contactId, ct);
        if (recipient?.UserId is not { } subject || !recipient.IsActive || recipient.Culture is not ("es" or "en")) return WhatsAppChatErrors.NotFound;
        var presentation = await settings.FindPresentationAsync(ct);
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(presentation.DefaultTimeZoneId, out _)) return WhatsAppAssistantErrors.Unavailable;
        // B5: without Formularios, Probar asks only for what is installed, like the conversation.
        return await capabilities.ForTestAsync(new AssistantChannelContext(ChannelId, actorUserId, subject, recipient.Culture, presentation.DefaultTimeZoneId,
            new([WhatsAppPermissions.ConfigureAssistant, WhatsAppPermissions.Read], []), Capabilities, [new("assistant_proposal", 2)])
        { InteractionMode = AssistantInteractionMode.Assistant, ChannelConversationId = contactId, PreloadedCapabilities = Preloaded }, ct);
    }

    /// <summary>
    /// The actions in their order: the agent's with the texts saved now (or the handoff that replaces what does not pass) and the
    /// forms with what they would fill. A proposal that no longer reads is left out. Why the model chose and what a form would fill
    /// are values of records: only a tester who reads them sees them (H4).
    /// </summary>
    public async Task<IReadOnlyList<WhatsAppAssistantAgentTestAction>> ActionsAsync(AssistantOperationResponse operation, WhatsAppAssistantAgentRow agent,
        AssistantChannelContext context, CancellationToken ct)
    {
        var actions = await StepsAsync(operation, agent, context, ct);
        return actions.Count == 0 || (await records.ReadAsync(context.ActorUserId, context.Culture, [], ct)).CanReadRecords
            ? actions
            : WithoutRecordValues(actions);
    }

    private async Task<IReadOnlyList<WhatsAppAssistantAgentTestAction>> StepsAsync(AssistantOperationResponse operation, WhatsAppAssistantAgentRow agent,
        AssistantChannelContext context, CancellationToken ct)
    {
        var proposals = WhatsAppAssistantReplyPolicy.Proposals(operation);
        if (proposals.Count == 0) return [];
        // A form, a question about which form or a support request goes alone, as in a conversation; mixed with other actions it hands off.
        if (proposals is [var single] && !WhatsAppAssistantReplyPolicy.IsAgent(single))
            return await NonAgentAsync(single, agent, context, ct) is { } action ? [action] : [];
        var (steps, failure) = proposals.All(WhatsAppAssistantReplyPolicy.IsAgent)
            ? WhatsAppAssistantReplyPolicy.Check(proposals, agent, context.Culture,
                await cannotHelp.ListTextsAsync(proposals, context.SubjectUserId!.Value, context.Culture, ct)) : ([], "replyNotAllowed");
        if (failure is not null)
            return [.. WhatsAppAssistantReplyPolicy.HandOff(proposals.FirstOrDefault(WhatsAppAssistantReplyPolicy.IsAgent) ?? proposals[0], agent,
                context.Culture, failure).Steps.Select(Action)];
        return [.. steps.Select(Action)];
    }

    /// <summary>
    /// What a tester without permission to read records sees (H4): nothing the model wrote, which may repeat a notice with the values
    /// of a response (why it chose and a drafted text), nor what a form would fill. The business's own texts stay.
    /// </summary>
    public static IReadOnlyList<WhatsAppAssistantAgentTestAction> WithoutRecordValues(IReadOnlyList<WhatsAppAssistantAgentTestAction> actions) =>
        [.. actions.Select(action => action with
        {
            Reason = "",
            Text = action.Kind == WhatsAppAssistantActionKind.DraftedReply ? null : action.Text,
            Form = action.Form is { } form ? form with { Fields = [] } : null,
        })];

    private async Task<WhatsAppAssistantAgentTestAction?> NonAgentAsync(
        AssistantObservedProposal proposal,
        WhatsAppAssistantAgentRow agent,
        AssistantChannelContext context,
        CancellationToken ct)
    {
        var subject = context.SubjectUserId!.Value;
        if (proposal.Payload is SupportRequestProposalPayload supportPayload)
        {
            var access = await support.FindAccessAsync(subject, ct);
            if (!access.IsEnabled || !access.CanRequest || access.ProposeCapability != proposal.Capability) return null;
            if (!WhatsAppAssistantSupportPolicy.HasActiveSupportCase(agent))
            {
                return Action(WhatsAppAssistantReplyPolicy.HandOff(proposal, agent, context.Culture, "replyNotAllowed").Steps[0]);
            }

            var preview = WhatsAppAssistantSupportText.FromProposal(Guid.CreateVersion7(), proposal.Id, supportPayload, photoCount: 0, context.Culture);
            if (preview is null) return null;
            var record = WhatsAppAssistantSupportPolicy.CaseRecord(agent, context.Culture);
            return new(
                WhatsAppAssistantActionKind.SupportRequest,
                record.CaseSource,
                record.CaseTitle,
                "",
                [],
                preview.Body,
                preview.Buttons?.Select(button => button.Title).ToArray(),
                null,
                null,
                null);
        }

        if (proposal.Capability is { Id: "forms.propose-registration", Version: 1 })
        {
            var prefill = await forms.ValidatePrefillAsync(new(subject, context.Culture, proposal) { RequiresChannelForm = true }, ct);
            if (prefill.IsFailure) return null;
            var name = prefill.Value.Form.Name.GetValueOrDefault(prefill.Value.Culture) ?? prefill.Value.Form.Name.Values.FirstOrDefault() ?? "";
            name = StructuredFormTitle.With(prefill.Value.Form.Icon, name);
            return new(WhatsAppAssistantActionKind.SendForm, WhatsAppAssistantCaseSource.Form, name, prefill.Value.Reason, [], null, null,
                new(name, [.. prefill.Value.Fields.Select(field => new WhatsAppAssistantAgentTestField(field.Label, field.DisplayValue))]), null, null);
        }

        if (proposal.Capability is not { Id: "forms.clarify-registration", Version: 1 }) return null;
        var clarification = await forms.ValidateClarificationAsync(new(subject, context.Culture, proposal) { RequiresChannelForm = true }, ct);
        return clarification.IsFailure ? null : new(WhatsAppAssistantActionKind.AskButtons, WhatsAppAssistantCaseSource.Form, null, "", [],
            clarification.Value.Question, [.. clarification.Value.Choices.Select(choice => choice.Label)], null, null, null);
    }

    private static WhatsAppAssistantAgentTestAction Action(WhatsAppAssistantReplyStep step) => new(step.Record.Kind, step.Record.CaseSource,
        step.Record.CaseTitle, step.Record.Reason, step.Record.Used, step.Text, step.Buttons, null, step.Record.HandoffReasonCode, step.Record.HandoffReason);
}
