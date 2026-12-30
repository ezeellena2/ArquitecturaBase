using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

// The dispatcher calls the owner outside its own UoW, then deduplicates the fixed reply in its existing outbox. An authoring
// proposal (a form, a catalog, an import, H4's people catalog or why nothing can be built) is only summarized here: its button
// creates it, or opens the import in the app. A read document's proposal (task 9 of the documents) goes to the inbox, which says
// what to tell the person.
internal sealed class WhatsAppAssistantTerminalPolicy(IStructuredAuthoringProposalChannel authoring,
    IStructuredMissingFormRequestSink missing, IPublicOrigin origin, IWhatsAppAssistantReader reader, WhatsAppAssistantDocumentPolicy documents,
    WhatsAppAssistantSpreadsheetPolicy spreadsheets, WhatsAppAssistantSupportPolicy support, WhatsAppAssistantCapabilityPolicy capabilities)
{
    public static bool Handles(AssistantObservedProposal proposal) =>
        proposal.Role is AssistantCapabilityRole.Authoring or AssistantCapabilityRole.MissingRequest
        || WhatsAppAssistantDocumentPolicy.Handles(proposal) || WhatsAppAssistantSpreadsheetPolicy.Handles(proposal);

    public bool HasDocumentEntry(AssistantChannelContext context) => capabilities.HasRole(context, AssistantCapabilityRole.DocumentEntry);

    /// <summary>
    /// Task 9: an interpretation that only loads a read document and closed without a proposal still goes to the inbox, which leaves it
    /// unclassified and offers what the person can complete. VC1-A (task 29): so does one that only loads a spreadsheet.
    /// </summary>
    public bool HandlesDocumentWithoutProposal(WhatsAppAssistantReferenceRow reference, AssistantOperationResponse operation) =>
        operation is { State: "completed", Proposal: null } && reference.AttachmentMessageId is not null
        && reference.Kind == WhatsAppAssistantRequestKind.Automatic && WhatsAppAssistantSuggestionPolicy.Context(reference) is var context
        && (capabilities.LoadsDocumentOnly(context) || capabilities.LoadsSpreadsheetOnly(context));

    /// <summary>VC1-A (task 29): whether an outcome registers the rows of a spreadsheet: their proposal, or a spreadsheet alone without one.</summary>
    public bool RegistersRows(WhatsAppAssistantReferenceRow reference, AssistantOperationResponse operation) =>
        operation.Proposal is { } proposal ? WhatsAppAssistantSpreadsheetPolicy.Handles(proposal)
            : HandlesDocumentWithoutProposal(reference, operation) && capabilities.LoadsSpreadsheetOnly(WhatsAppAssistantSuggestionPolicy.Context(reference));

    public async Task<Result<WhatsAppAssistantTerminalResponse?>> ApplyAsync(WhatsAppAssistantReferenceRow reference,
        WhatsAppAssistantSourceRow source, AssistantOperationResponse operation, CancellationToken ct)
    {
        var documentOnly = HandlesDocumentWithoutProposal(reference, operation);
        var supportProposal = WhatsAppAssistantSupportPolicy.Handles(operation.Proposal);
        if (!CanApply(operation, documentOnly, supportProposal))
            return Result.Success<WhatsAppAssistantTerminalResponse?>(null);
        if (operation.RequestId != reference.RequestId || source.Id != reference.SourceMessageId || source.ContactId != reference.ContactId)
            return WhatsAppAssistantErrors.InvalidProposal;
        var context = WhatsAppAssistantSuggestionPolicy.Context(reference);
        if (!MatchesContext(reference, context)) return WhatsAppAssistantErrors.InvalidProposal;

        var automatic = reference.Kind == WhatsAppAssistantRequestKind.Automatic;
        if (supportProposal)
            return await support.PrepareProposalAsync(reference, operation, context, ct);
        // VC1-A (task 29): the rows of a spreadsheet go to the inbox in the person's own conversation, which says what became of each; a
        // spreadsheet alone that closed without a proposal too, which the inbox leaves unclassified with the forms to choose.
        if (RegistersRows(reference, operation))
            return automatic ? await spreadsheets.RegisterAsync(reference, source, operation, context, ct)
                : new WhatsAppAssistantTerminalResponse(operation.Proposal?.Id ?? reference.RequestId, null, context.Culture);
        // A read document goes to the inbox in the person's own conversation, which says what to answer.
        if (documentOnly || WhatsAppAssistantDocumentPolicy.Handles(operation.Proposal!))
            return automatic ? await documents.RegisterAsync(reference, operation, context, ct) : new WhatsAppAssistantTerminalResponse(operation.Proposal?.Id ?? reference.RequestId, null, context.Culture);
        var proposal = operation.Proposal!;
        return proposal.Role == AssistantCapabilityRole.MissingRequest
            ? await CaptureMissingAsync(source, context, proposal, operation.Provenance!, automatic, ct)
            : await SummarizeAsync(reference, proposal, context, automatic, ct);
    }

    private static bool CanApply(AssistantOperationResponse operation, bool documentOnly, bool supportProposal)
    {
        if (operation.State != "completed") return false;
        if (documentOnly) return true;
        return operation.Provenance is not null && (supportProposal || operation.Proposal is { } proposal && Handles(proposal));
    }

    private static bool MatchesContext(WhatsAppAssistantReferenceRow reference, AssistantChannelContext context)
    {
        var automatic = reference.Kind == WhatsAppAssistantRequestKind.Automatic;
        return context.ActorUserId == reference.ActorUserId && context.SubjectUserId == reference.SubjectUserId
            && context.ChannelId == (automatic ? "whatsapp-assistant" : "whatsapp-manual")
            && context.InteractionMode == (automatic ? AssistantInteractionMode.Assistant : AssistantInteractionMode.Manual)
            && (!automatic || reference.ActorUserId == reference.SubjectUserId);
    }

    private async Task<Result<WhatsAppAssistantTerminalResponse?>> SummarizeAsync(WhatsAppAssistantReferenceRow reference,
        AssistantObservedProposal proposal, AssistantChannelContext context, bool automatic, CancellationToken ct)
    {
        if (!automatic) return new WhatsAppAssistantTerminalResponse(proposal.Id, null, context.Culture);
        var summary = authoring.Summarize(reference.RequestId, proposal, context.Culture);
        // Asking what to build with a spreadsheet in the conversation asks what to do with it.
        var spreadsheet = summary is { Kind: StructuredAuthoringKind.Declined, Reason: "unclear" } && await HasSpreadsheetAsync(reference, ct);
        var reply = summary is null ? null
            : WhatsAppAssistantAuthoringText.Summary(reference.RequestId, proposal.Id, summary, context.Culture, origin.Value, spreadsheet);
        return reply is null ? WhatsAppAssistantErrors.Unavailable : reply;
    }

    private async Task<Result<WhatsAppAssistantTerminalResponse?>> CaptureMissingAsync(WhatsAppAssistantSourceRow source,
        AssistantChannelContext context, AssistantObservedProposal proposal, AssistantOperationProvenance provenance, bool automatic, CancellationToken ct)
    {
        var captured = await missing.CaptureAsync(new StructuredMissingFormRequestCaptureRequest(source.Id, source.OccurredAtUtc, context, proposal, provenance), ct);
        if (captured.IsFailure) return captured.Error;
        // O55: the form exists and is completed only in the app: nothing was recorded, and the reply says where to load it.
        if (captured.Value.AppOnlyForm is { } appOnly)
            return new WhatsAppAssistantTerminalResponse(proposal.Id, automatic ? AppOnlyText(appOnly, context.Culture) : null, context.Culture);
        return new WhatsAppAssistantTerminalResponse(proposal.Id, automatic ? AssistantTerminalTexts.Get("MissingFormRequested", context.Culture) : null, context.Culture);
    }

    /// <summary>
    /// AB-352: the conversation goes to a person, so the file of its message goes to the inbox for the team, without a deadline: no form
    /// went out to wait for. Only when its person could load it in this turn, with what the model read of it when it also proposed loading it.
    /// What the inbox answered; null when there was nothing to keep.
    /// </summary>
    public async Task<StructuredDocumentReplyKind?> KeepForTeamAsync(WhatsAppAssistantReferenceRow reference, WhatsAppAssistantSourceRow source, AssistantOperationResponse operation,
        CancellationToken ct)
    {
        var context = WhatsAppAssistantSuggestionPolicy.Context(reference);
        var proposals = WhatsAppAssistantReplyPolicy.Proposals(operation);
        if (capabilities.HasRole(context, AssistantCapabilityRole.SpreadsheetRows))
            return await spreadsheets.KeepForTeamAsync(reference, source, proposals.FirstOrDefault(WhatsAppAssistantSpreadsheetPolicy.Handles),
                context.Culture, ct);
        return HasDocumentEntry(context)
            ? await documents.KeepForTeamAsync(reference, proposals.FirstOrDefault(WhatsAppAssistantDocumentPolicy.Handles),
                context.Culture, ct)
            : null;
    }

    // «El formulario «…» ya existe y se completa desde la app: <link>», or without the link when the app has no public origin.
    private string AppOnlyText(StructuredAppOnlyForm form, string culture) => origin.Value is { } publicOrigin
        ? string.Format(System.Globalization.CultureInfo.InvariantCulture, AssistantTerminalTexts.Get("MissingFormInApp", culture), form.Name,
            new Uri(publicOrigin, form.AppPath.TrimStart('/')).AbsoluteUri)
        : string.Format(System.Globalization.CultureInfo.InvariantCulture, AssistantTerminalTexts.Get("MissingFormInAppWithoutLink", culture), form.Name);

    // The conversation has a spreadsheet when this request carries one or an operation it continues did, as the engine inherits it:
    // the references of a conversation chain by the operation each one continues.
    public async Task<bool> HasSpreadsheetInChainAsync(Guid contactId, Guid requestId, CancellationToken ct) =>
        await reader.FindAsync(contactId, requestId, ct) is { } first && await HasSpreadsheetAsync(first, ct);

    private async Task<bool> HasSpreadsheetAsync(WhatsAppAssistantReferenceRow reference, CancellationToken ct)
    {
        var seen = new HashSet<Guid>();
        for (var current = reference; current is not null;
             current = current.PreviousRequestId is { } previous && seen.Add(previous) ? await reader.FindAsync(reference.ContactId, previous, ct) : null)
            // The latest file decides, as the engine inherits it: a read document (task 9) is not a spreadsheet.
            if (current.AttachmentMessageId is { } attachment) return await reader.FindDocumentAsync(reference.ContactId, attachment, ct) is null;
        return false;
    }
}
