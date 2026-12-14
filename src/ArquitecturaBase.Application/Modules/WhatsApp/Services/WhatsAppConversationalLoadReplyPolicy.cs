using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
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
    WhatsAppAssistantAutomaticPolicy automatic, IWhatsAppSendQueue sendQueue, IPhoneNumberParser phoneNumbers, TimeProvider clock)
{
    /// <summary>
    /// Answers the tap with the text in the load's language (the account's, without a load) and the business's zone; false when it is
    /// not answered (manual, no account, already answered). The reference keeps the context as it is captured, so the dispatch revalidates it.
    /// </summary>
    public async Task<bool> ReplyAsync(WhatsAppContact contact, Guid tapId, string? culture, Func<string, string, string> body,
        CancellationToken cancellationToken)
    {
        if (contact.Mode != WhatsAppConversationMode.Assistant || contact.WaId is null) return false;
        var captured = await access.CaptureAsync(contact, null, cancellationToken);
        if (captured.IsFailure || captured.Value.Context.SubjectUserId is not { } subject
            || await requests.GetBySourceAsync(contact.Id, tapId, WhatsAppAssistantRequestKind.Automatic, cancellationToken) is not null) return false;
        var context = captured.Value.Context;
        var language = culture ?? context.Culture;
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var row = WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), contact.Id, tapId, subject, subject, WhatsAppAssistantRequestKind.Automatic,
            contact.ModeRevision, contact.LinkRevision, JsonSerializer.Serialize(context, JsonSerializerOptions.Web), nowUtc, nowUtc.AddDays(1));
        requests.Add(row);
        return automatic.AcceptTerminal(contact, row, new WhatsAppAssistantTerminalResponse(row.RequestId, body(language, context.TimeZoneId), language))
            ? true : throw new InvalidOperationException("The WhatsApp assistant did not take the load's reply; the tap stays pending for the next round.");
    }

    /// <summary>
    /// Rule 4, step 1: the person can still be answered and save from here, as when the load started: an active account linked to the
    /// chat, with its number confirmed and its language, and the window open.
    /// </summary>
    public async Task<bool> CanConfirmAsync(WhatsAppContact contact, CancellationToken cancellationToken) =>
        WhatsAppChatService.IsReplyWindowOpen(contact, clock.GetUtcNow().UtcDateTime)
        && (await access.CaptureAsync(contact, null, cancellationToken)).IsSuccess;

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

    /// <summary>CC-D8: the notice names the sealed time.</summary>
    public static string Expired(int hours, string culture) =>
        hours == 1 ? Text("LoadExpiredOneHour", culture) : Text("LoadExpiredHours", culture, hours);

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
            : Text("LoadDocumentGone", culture, file.Name)));

    private static TimeZoneInfo Zone(string timeZoneId) =>
        TimeZoneInfo.TryFindSystemTimeZoneById(timeZoneId, out var zone) ? zone : TimeZoneInfo.Utc;
}
