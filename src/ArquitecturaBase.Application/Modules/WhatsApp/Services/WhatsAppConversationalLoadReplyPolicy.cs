using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338: the fixed texts a load answers its taps with, in the caller's unit of work and under its lock of the contact. A text
/// answers a tap of the person, so it never goes out of the window (rule 2): it is a reference of its own on the tap, accepted like
/// the reply to an authoring summary's button (IA3-A), and goes out only while the conversation is with the assistant. When the
/// person can no longer be answered there (another account), the notice goes to the number, as support's (Fase 7). It never saves.
/// </summary>
internal sealed class WhatsAppConversationalLoadReplyPolicy(WhatsAppAssistantAccessPolicy access, IWhatsAppAssistantRepository requests,
    WhatsAppAssistantAutomaticPolicy automatic, IWhatsAppSendQueue sendQueue, IPhoneNumberParser phoneNumbers, IPublicOrigin origin, TimeProvider clock,
    IStructuredConversationSource? conversationSource = null)
{
    /// <summary>
    /// Answers the tap with the text in the load's language (the account's, without a load) and the business's zone; false when it is
    /// not answered (manual, no account, already answered). The reference keeps the context as it is captured, so the dispatch revalidates it.
    /// </summary>
    public async Task<bool> ReplyAsync(WhatsAppContact contact, Guid tapId, string? culture, Func<string, string, string> body,
        CancellationToken cancellationToken)
    {
        if (await ReferAsync(contact, tapId, cancellationToken) is not ({ } row, { } context)) return false;
        return Answer(contact, row, context, culture, body);
    }

    /// <summary>Answers on a reference of <see cref="ReferAsync"/> with the text, in the load's language and the business's zone.</summary>
    public bool Answer(WhatsAppContact contact, WhatsAppAssistantRequest row, AssistantChannelContext context, string? culture, Func<string, string, string> body)
    {
        var language = culture ?? context.Culture;
        return automatic.AcceptTerminal(contact, row, new WhatsAppAssistantTerminalResponse(row.RequestId, body(language, context.TimeZoneId), language))
            ? true : throw new InvalidOperationException("The WhatsApp assistant did not take the load's reply; the tap stays pending for the next round.");
    }

    /// <summary>
    /// The reference that answers a tap, added pending, with the context as it is captured now; null when it is not answered (manual, no
    /// account, already answered). CC-D10 answers on it with the load's own messages.
    /// </summary>
    public async Task<(WhatsAppAssistantRequest Row, AssistantChannelContext Context)?> ReferAsync(WhatsAppContact contact, Guid tapId,
        CancellationToken cancellationToken)
    {
        if (contact.Mode != WhatsAppConversationMode.Assistant || contact.WaId is null) return null;
        var captured = await access.CaptureAsync(contact, null, cancellationToken);
        if (captured.IsFailure || captured.Value.Context.SubjectUserId is not { } subject
            || await requests.GetBySourceAsync(contact.Id, tapId, WhatsAppAssistantRequestKind.Automatic, cancellationToken) is not null) return null;
        var context = captured.Value.Context;
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var row = WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), contact.Id, tapId, subject, subject, WhatsAppAssistantRequestKind.Automatic,
            contact.ModeRevision, contact.LinkRevision, JsonSerializer.Serialize(context, JsonSerializerOptions.Web), nowUtc, nowUtc.AddDays(1));
        requests.Add(row);
        return (row, context);
    }

    /// <summary>
    /// Rule 4, step 1: the person can still be answered and save from here, as when the load started: an active account linked to the
    /// chat, with its number confirmed and its language, and the window open.
    /// </summary>
    public async Task<bool> CanConfirmAsync(WhatsAppContact contact, CancellationToken cancellationToken) =>
        WhatsAppChatService.IsReplyWindowOpen(contact, clock.GetUtcNow().UtcDateTime)
        && (await access.CaptureAsync(contact, null, cancellationToken)).IsSuccess
        && contact.UserId is { } actor
        && (conversationSource is null || await conversationSource.CanCreateAsync(actor, cancellationToken));

    /// <summary>
    /// Rule 5: the account of the conversation changed, or it can no longer save from here. The notice says nothing of what changed,
    /// goes to the number and only while the window is open: the load answers only messages of the person.
    /// </summary>
    public ValueTask<bool> NoticeUnavailableAsync(WhatsAppContact contact, string culture, CancellationToken cancellationToken) =>
        contact.Mode != WhatsAppConversationMode.Assistant || !WhatsAppChatService.IsReplyWindowOpen(contact, clock.GetUtcNow().UtcDateTime)
            || WhatsAppIds.Parse(phoneNumbers, contact.WaId) is not { IsSuccess: true } phone
            ? ValueTask.FromResult(false)
            : sendQueue.TryEnqueueAsync(new WhatsAppTextMessage(phone.Value, Text("LoadUnavailable", culture)), cancellationToken);

    public static string Text(string key, string culture, params object[] values) =>
        values.Length == 0 ? AssistantTerminalTexts.Get(key, culture) : DisplayNumbers.Format(culture, AssistantTerminalTexts.Get(key, culture), values);

    /// <summary>CC-D8: the notice names the sealed time and, when its owner gives it, the form (B3).</summary>
    public static string Expired(int hours, string culture, string? form = null) => form is null
        ? hours == 1 ? Text("LoadExpiredOneHour", culture) : Text("LoadExpiredHours", culture, hours)
        : hours == 1 ? Text("LoadExpiredNamedOneHour", culture, form) : Text("LoadExpiredNamedHours", culture, form, hours);

    /// <summary>B3: a load cancelled, naming its form when its owner gives it.</summary>
    public static string Cancelled(string? form, string culture) =>
        form is null ? Text("LoadCancelled", culture) : Text("LoadCancelledNamed", culture, form);

    /// <summary>
    /// B3: a saved response by its number as the form shows it, with the address of the app where it is seen (none without a public
    /// origin) and whether it waits for an approval. Without what the owner says of it, its bare number. A number is an identifier: it
    /// goes as text, without thousands.
    /// </summary>
    public string Saved(StructuredRecordPresentation? saved, long number, string culture) => Saved(saved, number, origin.Value, culture);

    public static string Saved(StructuredRecordPresentation? saved, long number, Uri? appOrigin, string culture)
    {
        if (saved is null) return Text("LoadSaved", culture, number.ToString(CultureInfo.InvariantCulture));
        var said = appOrigin is { } publicOrigin
            ? Text("LoadSavedLink", culture, saved.Number, new Uri(publicOrigin, saved.AppPath.TrimStart('/')).AbsoluteUri)
            : Text("LoadSavedNumber", culture, saved.Number);
        return saved.AwaitingApproval ? said + " " + Text("LoadAwaitingApproval", culture) : said;
    }

    /// <summary>The owner's reason, as its errors say it, or a generic text when it has none in that language.</summary>
    public static string NotSaved(string? code, string culture) =>
        code is not null && ErrorMessages.ResourceManager.GetString(code, CultureInfo.GetCultureInfo(culture)) is { Length: > 0 } reason
            ? Text("LoadNotSaved", culture, reason) : Text("LoadNotSavedGeneric", culture);

    /// <summary>
    /// Rule 2: a file whose copy the retention removed is named by its time (a photo, in the business's zone) or by its name, one per
    /// line.
    /// </summary>
    public static string FilesGone(IReadOnlyList<WhatsAppConversationalLoadGoneFile> files, string culture, string timeZoneId) =>
        string.Join('\n', files.Select(file => file.IsPhoto
            ? Text("LoadPhotoGone", culture, TimeZoneInfo.ConvertTimeFromUtc(file.ReceivedAtUtc, Zone(timeZoneId)).ToString("HH:mm", CultureInfo.InvariantCulture))
            : Text("LoadDocumentGone", culture, WhatsAppConversationalLoadTextPolicy.Escape(file.Name))));

    private static TimeZoneInfo Zone(string timeZoneId) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone) ? zone : TimeZoneInfo.Utc;
}
