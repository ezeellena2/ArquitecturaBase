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

    public async Task<Result<WhatsAppAssistantContextResponse>> CaptureAsync(WhatsAppContact contact, Guid? operatorUserId, CancellationToken ct, bool spreadsheet = false, Guid? recordId = null)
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
            [], [])
        { InteractionMode = automatic ? AssistantInteractionMode.Assistant : AssistantInteractionMode.Manual,
            ChannelConversationId = automatic ? null : contact.Id };
        context = await capabilities.ForConversationAsync(context, automatic, ct, spreadsheet);
        if (recordId is { } record) context = capabilities.ForCapturedRecord(context, record);
        return new WhatsAppAssistantContextResponse(context, WhatsAppFormRecipientRevision.Create(actorUserId, recipient));
    }

    /// <summary>AB-437: whether the turn goes with the saved agent, which its context preloads (Casos del asistente).</summary>
    public static bool WithSavedAgent(AssistantChannelContext context) =>
        context.PreloadedCapabilities?.Any(WhatsAppAssistantAgentCapabilitySource.IsAgent) == true;

    public static bool IsPhotoKey(string? storageKey) =>
        WhatsAppReceivedDocumentPreparationPolicy.TryParseKey(storageKey, out _, out var kind)
        && kind is StructuredDocumentKind.Jpeg or StructuredDocumentKind.Png;

    private static bool IsExternalCapability(AssistantCapabilityReference capability) =>
        capability != AssistantReadProposal.Reference && !capability.Id.StartsWith("forms.", StringComparison.Ordinal)
        && !capability.Id.StartsWith("whatsapp.", StringComparison.Ordinal);

    /// <summary>Whether a sealed context only loads a spreadsheet.</summary>
    public static bool LoadsSpreadsheetOnly(AssistantChannelContext context) =>
        context.AllowedCapabilities.Count == StructuredContinuation.Spreadsheet.Count && context.AllowedCapabilities.All(StructuredContinuation.Spreadsheet.Contains);

    /// <summary>Whether a sealed context only loads a document.</summary>
    public static bool LoadsDocumentOnly(AssistantChannelContext context) =>
        context.AllowedCapabilities.Contains(WhatsAppAssistantDocumentPolicy.ProposeEntry)
        && context.AllowedCapabilities.All(capability => StructuredContinuation.Document.Contains(capability) || IsExternalCapability(capability));

    public static bool LoadsConversation(AssistantChannelContext context) =>
        context.AllowedCapabilities.Contains(LoadProposal);

    /// <summary>The load's read and proposal (<c>WhatsAppConversationalLoadCapabilitySource</c>).</summary>
    public static readonly AssistantCapabilityReference LoadReading = new(WhatsAppConversationalLoadCapabilitySource.ReadId, 1);
    public static readonly AssistantCapabilityReference LoadProposal = new(WhatsAppConversationalLoadCapabilitySource.ProposeId, 1);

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
            !await capabilities.CanDeliverAsync(captured.Value.Context, personalRead, ct)))
            return WhatsAppAssistantErrors.Forbidden;
        return original is not null && original.ActorUserId == captured.Value.Context.ActorUserId
            && original.SubjectUserId == captured.Value.Context.SubjectUserId && original.ChannelId == captured.Value.Context.ChannelId
            && original.InteractionMode == captured.Value.Context.InteractionMode
            && (original.ChannelConversationId is null || original.ChannelConversationId == captured.Value.Context.ChannelConversationId)
            && original.Culture == captured.Value.Context.Culture ? null : WhatsAppAssistantErrors.StateConflict;
    }
}

internal sealed record WhatsAppAssistantContextResponse(AssistantChannelContext Context, string RecipientRevision);
