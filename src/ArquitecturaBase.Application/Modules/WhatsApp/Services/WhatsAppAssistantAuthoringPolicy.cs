using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

// The owners' part of a tap on an authoring summary, outside any channel transaction: only the latest summary's buttons count,
// «Cambiar algo» waits for the change, and «Crear» reads the operation again and lets its owner create it once, if the chat is still
// in Assistant and linked to the same account at the same revision (H20; the transaction checks it again). «Revisar importación»
// (IA, Stage 2) reads it again too and answers with the link the owner builds, without creating anything.
internal sealed class WhatsAppAssistantAuthoringPolicy(IWhatsAppAssistantReader reader, IAssistantOperations operations,
    IStructuredAuthoringProposalChannel authoring, IPublicOrigin origin)
{
    public async Task<WhatsAppAssistantAuthoringReply?> ReplyAsync(Guid contactId, WhatsAppAssistantChoiceRow tap, CancellationToken ct)
    {
        if (!WhatsAppAssistantAuthoringReplyCodec.TryParse(tap.ReplyId, out var requestId, out var proposalId, out var action)) return null;
        var reference = await reader.FindAsync(contactId, requestId, ct);
        if (reference is not { Kind: WhatsAppAssistantRequestKind.Automatic, State: WhatsAppAssistantRequestState.Sent } || reference.ProposalId != proposalId)
            return null;
        var culture = WhatsAppAssistantSuggestionPolicy.Context(reference).Culture;
        if (await reader.FindLatestAuthoringRequestAsync(contactId, ct) != requestId)
            return new(reference, WhatsAppAssistantAuthoringText.Text("AuthoringReplaced", culture), culture, null);
        if (action == WhatsAppAssistantAuthoringReplyCodec.Change)
            return new(reference, WhatsAppAssistantAuthoringText.Text("AuthoringChangePrompt", culture), culture, requestId);
        var review = action == WhatsAppAssistantAuthoringReplyCodec.Review;
        var failed = WhatsAppAssistantAuthoringText.Text(review ? "AuthoringImportUnavailable" : "AuthoringNotCreated", culture);
        var context = WhatsAppAssistantSuggestionPolicy.Context(reference);
        var operation = await operations.GetAsync(context, requestId, ct);
        if (operation.IsFailure || operation.Value.Provenance is not {} provenance || WhatsAppAssistantReplyPolicy.Chosen(operation.Value, proposalId) is not {} proposal
            || origin.Value is not {} publicOrigin)
            return new(reference, failed, culture, null);
        if (review)
            return new(reference, WhatsAppAssistantAuthoringText.Review(authoring.Summarize(requestId, proposal, culture), culture, publicOrigin) ?? failed,
                culture, null);
        // Whoever has the phone after the number was unlinked does not create in the account's name: nothing is created or answered.
        if (!await reader.ExistsCurrentLinkAsync(reference, ct)) return null;
        var created = await authoring.CreateAsync(new(requestId, context, proposal, provenance), ct);
        return new(reference, created.IsSuccess ? WhatsAppAssistantAuthoringText.Created(created.Value, culture, publicOrigin)
            : WhatsAppAssistantAuthoringText.Text(RefusalText(created.Error), culture), culture, null);
    }

    // F22: the reasons the person can act on (a name taken, a catalog the proposal uses that is gone, a missing permission) are said;
    // any other failure keeps the general text.
    private static string RefusalText(Error error) => error.Code switch
    {
        "Forms.Definition.NameTaken" or "Forms.Catalog.NameTaken" => "AuthoringNameTaken",
        "Forms.Definition.CatalogUnavailable" or "Forms.Record.CatalogUnavailable" => "AuthoringCatalogUnavailable",
        _ when error.Type == ErrorType.Forbidden => "AuthoringNoPermission",
        _ => "AuthoringNotCreated",
    };
}

internal sealed record WhatsAppAssistantAuthoringReply(WhatsAppAssistantReferenceRow Reference, string Body, string Culture, Guid? ChangeRequestId)
{
    public override string ToString() => "WhatsAppAssistantAuthoringReply { Content = [REDACTED] }";
}
