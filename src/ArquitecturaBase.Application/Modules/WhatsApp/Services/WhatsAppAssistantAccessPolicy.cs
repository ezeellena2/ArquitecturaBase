using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.Identity;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantAccessPolicy(IUserReader users, IPermissionService permissions, ICurrentUser currentUser,
    IWhatsAppFormRecipientReader recipients, WhatsAppFormActionPolicy recipientGuard, ISystemSettingsReader settings, TimeProvider clock,
    WhatsAppAssistantCapabilityPolicy capabilities)
{
    public async Task<Result<UserAccount>> RequireOperatorAsync(CancellationToken ct)
    {
        if (currentUser.UserId is not { } actor) return WhatsAppAssistantErrors.SessionRequired;
        return await AuthorizeOperatorAsync(actor, ct);
    }

    private async Task<Result<UserAccount>> AuthorizeOperatorAsync(Guid actor, CancellationToken ct)
    {
        var account = await users.FindByIdAsync(actor, ct);
        if (account is not { IsActive: true } || !await permissions.HasPermissionAsync(actor, WhatsAppPermissions.Read, ct)
            || !await permissions.HasPermissionAsync(actor, WhatsAppPermissions.Send, ct)) return WhatsAppAssistantErrors.Forbidden;
        return account;
    }

    public async Task<Result<WhatsAppAssistantContextResponse>> CaptureAsync(WhatsAppContact contact, Guid? operatorUserId, CancellationToken ct, bool spreadsheet = false)
    {
        var automatic = operatorUserId is null;
        if (contact.Mode != (automatic ? WhatsAppConversationMode.Assistant : WhatsAppConversationMode.Manual))
            return WhatsAppAssistantErrors.StateConflict;
        var recipient = await recipients.FindAsync(contact.Id, ct);
        if (recipient?.UserId is not { } subject || recipient.UserId != contact.UserId || !recipient.IsActive
            || recipient.Culture is not ("es" or "en")
            || await recipientGuard.ValidateAsync(contact, subject, null, ct) is not null) return WhatsAppAssistantErrors.Unavailable;
        if (operatorUserId is { } actor && (await AuthorizeOperatorAsync(actor, ct)).IsFailure) return WhatsAppAssistantErrors.Forbidden;
        var presentation = await settings.FindPresentationAsync(ct);
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(presentation.DefaultTimeZoneId, out _)) return WhatsAppAssistantErrors.Unavailable;
        var actorUserId = operatorUserId ?? subject;
        var context = new AssistantChannelContext(automatic ? "whatsapp-assistant" : "whatsapp-manual", actorUserId, subject, recipient.Culture,
            presentation.DefaultTimeZoneId, new(automatic ? [] : [WhatsAppPermissions.Read, WhatsAppPermissions.Send], []),
            [new("forms.assistant-candidates", 1), new("forms.propose-registration", 1), new("forms.clarify-registration", 1),
                new("whatsapp.offered-forms", 1), new("whatsapp.no-reply", 1), new("whatsapp.decline-form", 1),
                new("forms.missing-request.propose",1)],
            [new("assistant_proposal", 1)])
        { InteractionMode = automatic ? AssistantInteractionMode.Assistant : AssistantInteractionMode.Manual,
            ChannelConversationId = automatic ? null : contact.Id };
        // Only the person's own conversation builds forms and catalogs (IA3-A); each one is offered by its own permissions. A catalog
        // maps the conversation's spreadsheet (version 2) and an import needs one: without a spreadsheet the engine leaves it out, so
        // a turn offers 15 definitions, or 16 with a spreadsheet, the cap (IA, Stage 2).
        if(automatic)context=context with {AllowedCapabilities=[..context.AllowedCapabilities,new("forms.catalog-filters.metadata",1),new("forms.catalog-filters.propose",1),
            new("forms.authoring.forms",1),new("forms.authoring.catalogs",1),new("forms.authoring.propose-form",2),new("forms.authoring.propose-catalog",2),
            new("forms.authoring.propose-import",1),new("forms.authoring.decline",1)]};
        // With a saved agent, its capabilities; and B5: without Formularios only what is installed, or the engine rejects every turn.
        context = await capabilities.ForConversationAsync(context, automatic, ct, spreadsheet);
        if (automatic && !spreadsheet && context.PreloadedCapabilities is { Count: > 0 } &&
            capabilities.ReadPermissions is { } required)
        {
            var granted = await permissions.GetPermissionsAsync(subject, ct);
            if (required.Actor.Concat(required.Subject).All(granted.Contains) &&
                (await capabilities.PersonalReads!.ListSourceCodesAsync(ct)).Count != 0)
                context = context with { AllowedCapabilities = [.. context.AllowedCapabilities, AssistantReadProposal.Reference] };
        }
        return new WhatsAppAssistantContextResponse(context, WhatsAppFormRecipientRevision.Create(actorUserId, recipient));
    }

    /// <summary>
    /// Casos del asistente: with a saved agent the engine preloads the agent, the form candidates and the conversation's history, so a
    /// common turn costs a proposal and the terminal. The agent's reply replaces «No responder», a draft and the knowledge it needs come
    /// in, and the offers come with the history, which is what a decline cites. The automatic channel closes on up to three proposals,
    /// in order; Atención manual keeps choosing one suggestion. With a spreadsheet and a profile qualified to draft it is 16 definitions.
    /// </summary>
    public static AssistantChannelContext WithAgent(AssistantChannelContext context, bool automatic)
    {
        AssistantCapabilityReference[] preloaded = [new("whatsapp.agent", 1), new("forms.assistant-candidates", 1), new("whatsapp.agent-history", 1)];
        AssistantCapabilityReference[] replaced = [new("whatsapp.no-reply", 1), new("whatsapp.offered-forms", 1), .. preloaded];
        return context with
        {
            PreloadedCapabilities = preloaded,
            AllowedCapabilities = [.. context.AllowedCapabilities.Where(capability => !replaced.Contains(capability)),
                new("whatsapp.reply", 1), new("whatsapp.draft-reply", 1), new("whatsapp.agent-knowledge", 1)],
            AllowedTerminals = [new("assistant_proposal", automatic ? 2 : 1)],
        };
    }

    /// <summary>AB-437: whether the turn goes with the saved agent, which its context preloads (Casos del asistente).</summary>
    public static bool WithSavedAgent(AssistantChannelContext context) =>
        context.PreloadedCapabilities?.Contains(new(WhatsAppAssistantAgentCapabilitySource.AgentId, 1)) == true;

    /// <summary>The documents' candidates and proposal (task 9 of the documents): what loads a read document into a form.</summary>
    public static readonly AssistantCapabilityReference[] DocumentCapabilities = [new("forms.documents.candidates", 1), new("forms.documents.propose-entry", 1)];

    /// <summary>
    /// A read document with its request (task 9): the person's automatic conversation, with or without an agent, plus the documents'
    /// candidates and proposal, so the model loads it or builds a form with it. Only a turn with a document declares them; the five
    /// that never go with one are left out by the engine: 13 definitions without an agent and 14 with one, within the sixteen.
    /// </summary>
    public static AssistantChannelContext WithDocument(AssistantChannelContext context) => context with
    {
        AllowedCapabilities = [.. context.AllowedCapabilities.Where(capability =>
            capability != AssistantReadProposal.Reference && !DocumentCapabilities.Contains(capability)), .. DocumentCapabilities],
    };

    /// <summary>
    /// A read document without a request (task 9; Fase 7 for a standalone photo): only loading it when the person can load documents,
    /// plus the support proposal capability when the standalone file is a photo and the person may request support.
    /// </summary>
    public static AssistantChannelContext ForDocument(AssistantChannelContext context, bool photo = false, bool canLoadDocument = true)
    {
        var external = photo
            ? context.AllowedCapabilities.Where(IsExternalCapability).ToArray()
            : [];
        var allowed = !photo || external.Length == 0
            ? DocumentCapabilities
            : canLoadDocument
                ? [.. DocumentCapabilities, .. external]
                : [new AssistantCapabilityReference("whatsapp.no-reply", 1), .. external];
        return context with
        {
            PreloadedCapabilities = null,
            AllowedTerminals = [new("assistant_proposal", 1)],
            AllowedCapabilities = allowed,
        };
    }

    public static bool IsPhotoKey(string? storageKey) =>
        WhatsAppReceivedDocumentPreparationPolicy.TryParseKey(storageKey, out _, out var kind)
        && kind is StructuredDocumentKind.Jpeg or StructuredDocumentKind.Png;

    public AssistantChannelContext Installed(AssistantChannelContext context) => capabilities.Installed(context);

    private static bool IsExternalCapability(AssistantCapabilityReference capability) =>
        capability != AssistantReadProposal.Reference && !capability.Id.StartsWith("forms.", StringComparison.Ordinal)
        && !capability.Id.StartsWith("whatsapp.", StringComparison.Ordinal);

    /// <summary>VC1-A (task 29): the candidates and the rows' proposal, what loads the rows of a spreadsheet into forms.</summary>
    public static readonly AssistantCapabilityReference[] SpreadsheetCapabilities = [new("forms.documents.candidates", 1), new("forms.documents.propose-rows", 1)];

    // The three that register with text, which a turn that loads a spreadsheet swaps for the loading ones.
    private static readonly AssistantCapabilityReference[] TextRegistration =
        [new("forms.assistant-candidates", 1), new("forms.propose-registration", 1), new("forms.clarify-registration", 1)];

    /// <summary>
    /// A spreadsheet to load with its request (decision 10): the person's automatic conversation, with or without an agent, with the loading
    /// capabilities instead of the three that register with text, so the model loads its rows or builds with it: 15 definitions without an
    /// agent and 16 with one, within the sixteen.
    /// </summary>
    public static AssistantChannelContext WithSpreadsheet(AssistantChannelContext context) => context with
    {
        PreloadedCapabilities = context.PreloadedCapabilities?.Where(capability => !TextRegistration.Contains(capability)).ToArray(),
        AllowedCapabilities = [.. context.AllowedCapabilities.Where(capability =>
            (capability.Id.StartsWith("forms.", StringComparison.Ordinal) || capability.Id.StartsWith("whatsapp.", StringComparison.Ordinal))
            && !TextRegistration.Contains(capability)
            && !SpreadsheetCapabilities.Contains(capability)),
            .. SpreadsheetCapabilities],
    };

    /// <summary>A spreadsheet to load without a request (decision 10): only loading it, with no preloads and one proposal.</summary>
    public static AssistantChannelContext ForSpreadsheet(AssistantChannelContext context) => context with
    {
        PreloadedCapabilities = null, AllowedTerminals = [new("assistant_proposal", 1)], AllowedCapabilities = SpreadsheetCapabilities,
    };

    /// <summary>
    /// A form chosen from the «No lo reconoce» list (task 9; VC1-A for a spreadsheet): the continuation only loads the file, a document or the rows
    /// of a spreadsheet, with that form fixed, so the candidates read shows only it.
    /// </summary>
    public static AssistantChannelContext Focused(AssistantChannelContext context, Guid definitionId, bool spreadsheet) =>
        (spreadsheet ? ForSpreadsheet(context) : ForDocument(context)) with { FocusDefinitionId = definitionId };

    /// <summary>Whether a sealed context only loads a spreadsheet (<see cref="ForSpreadsheet"/>).</summary>
    public static bool LoadsSpreadsheetOnly(AssistantChannelContext context) =>
        context.AllowedCapabilities.Count == SpreadsheetCapabilities.Length && context.AllowedCapabilities.All(SpreadsheetCapabilities.Contains);

    /// <summary>Whether a sealed context only loads a document (<see cref="ForDocument"/>).</summary>
    public static bool LoadsDocumentOnly(AssistantChannelContext context) =>
        context.AllowedCapabilities.Contains(WhatsAppAssistantDocumentPolicy.ProposeEntry)
        && context.AllowedCapabilities.All(capability => DocumentCapabilities.Contains(capability) || IsExternalCapability(capability));

    /// <summary>
    /// AB-338, rule 7: with a load in course the turn reads the load, preloaded, and proposes what the message does to it, instead of
    /// the general catalog, with or without an agent: one definition and one proposal. What else the person asks after cancelling is
    /// attended by the general turn (CC-D6).
    /// </summary>
    public static AssistantChannelContext ForConversationalLoad(AssistantChannelContext context) => context with
    {
        PreloadedCapabilities = [LoadReading],
        AllowedCapabilities = [LoadProposal],
        AllowedTerminals = [new("assistant_proposal", 1)],
    };

    /// <summary>Whether a sealed context is a load's (<see cref="ForConversationalLoad"/>).</summary>
    public static bool LoadsConversation(AssistantChannelContext context) =>
        context.AllowedCapabilities.Contains(LoadProposal);

    /// <summary>The load's read and proposal (<c>WhatsAppConversationalLoadCapabilitySource</c>).</summary>
    public static readonly AssistantCapabilityReference LoadReading = new("whatsapp.form-load", 1);
    public static readonly AssistantCapabilityReference LoadProposal = new("whatsapp.form-load.propose", 1);

    // A suggestion after a capture (C4) keeps its own contract, with or without an agent: its tools, no preloads and one proposal.
    public static AssistantChannelContext ForCapturedRecord(AssistantChannelContext context, Guid recordId)=>context with
    {
        SourceRecordId = recordId, PreloadedCapabilities = null, AllowedTerminals = [new("assistant_proposal", 1)],
        AllowedCapabilities = [new("whatsapp.offered-forms", 1), new("whatsapp.no-reply", 1), new("whatsapp.decline-form", 1),
            new("forms.suggestion-candidates", 1), new("forms.propose-suggestion", 1)]
    };

    public async Task<Result<string>> CaptureConfiguredCultureAsync(WhatsAppContact contact,CancellationToken ct)
    {
        var recipient=await recipients.FindAsync(contact.Id,ct);
        if(recipient?.UserId is not {} subject || subject!=contact.UserId || !recipient.IsActive || recipient.Culture is not ("es" or "en")
            || await recipientGuard.ValidateAsync(contact,subject,null,ct) is not null) return WhatsAppAssistantErrors.Unavailable;
        return recipient.Culture;
    }

    /// <summary>The conversation is still the one the reference was made in: the same person, link and mode (H5 hands off only there).</summary>
    public static bool InSameConversation(WhatsAppContact contact, WhatsAppAssistantReferenceRow reference) => contact.Id == reference.ContactId
        && contact.UserId == reference.SubjectUserId && contact.LinkRevision == reference.LinkRevision && contact.ModeRevision == reference.ModeRevision;

    public async Task<Error?> RevalidateAsync(WhatsAppContact contact, WhatsAppAssistantReferenceRow reference, CancellationToken ct,
        AssistantReadProposal? personalRead = null)
    {
        if (!InSameConversation(contact, reference) || clock.GetUtcNow().UtcDateTime >= reference.ContentExpiresAtUtc)
            return WhatsAppAssistantErrors.StateConflict;
        if(reference.IsAlways && reference.Kind==WhatsAppAssistantRequestKind.Manual && reference.ActorUserId is null && reference.ContextJson is null)
        {
            var currentCulture=await CaptureConfiguredCultureAsync(contact,ct);
            return currentCulture.IsFailure?currentCulture.Error:currentCulture.Value==reference.CapturedCulture?null:WhatsAppAssistantErrors.StateConflict;
        }
        AssistantChannelContext? original;
        try { original = reference.ContextJson is {} json ? JsonSerializer.Deserialize<AssistantChannelContext>(json, JsonSerializerOptions.Web) : null; }
        catch (JsonException) { return WhatsAppAssistantErrors.StateConflict; }
        var captured = await CaptureAsync(contact, reference.Kind == WhatsAppAssistantRequestKind.Manual ? reference.ActorUserId : null, ct);
        if (captured.IsFailure) return captured.Error;
        if (personalRead is not null && (original?.AllowedCapabilities.Contains(AssistantReadProposal.Reference) != true ||
            capabilities.PersonalReads is not { } owner || !await owner.CanDeliverAsync(captured.Value.Context, personalRead, ct)))
            return WhatsAppAssistantErrors.Forbidden;
        return original is not null && original.ActorUserId == captured.Value.Context.ActorUserId
            && original.SubjectUserId == captured.Value.Context.SubjectUserId && original.ChannelId == captured.Value.Context.ChannelId
            && original.InteractionMode == captured.Value.Context.InteractionMode
            && (original.ChannelConversationId is null || original.ChannelConversationId == captured.Value.Context.ChannelConversationId)
            && original.Culture == captured.Value.Context.Culture ? null : WhatsAppAssistantErrors.StateConflict;
    }

}

internal sealed record WhatsAppAssistantContextResponse(AssistantChannelContext Context, string RecipientRevision);
