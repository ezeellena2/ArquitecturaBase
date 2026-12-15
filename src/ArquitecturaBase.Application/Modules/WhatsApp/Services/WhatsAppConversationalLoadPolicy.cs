using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338: what a tap does with its load, what the owner's answer does with it, and when a confirmation that keeps failing gives up,
/// in the unit of work of <see cref="WhatsAppConversationalLoadStateService"/> and under its lock of the contact. It never saves nor marks.
/// The texts go in the load's language; what they say of the form (its name, the number of a saved response) is read from its owner,
/// without values, under the same lock.
/// </summary>
internal sealed class WhatsAppConversationalLoadPolicy(IWhatsAppConversationRepository conversations, IWhatsAppSettingsReader settings,
    WhatsAppConversationalLoadReplyPolicy replies, WhatsAppConversationalLoadFilePolicy files, WhatsAppConversationalLoadTurnPolicy turns,
    IStructuredConversationSource forms, TimeProvider clock)
{
    /// <summary>The reason a contact is handed to a person when the confirmation of its load gives up.</summary>
    internal const string ConfirmFailedHandoff = "conversationalLoad";

    /// <summary>
    /// Answers the tap here; or, for «Confirmar» of the latest summary, takes the receipt of its revision (step 1 of confirming), and
    /// the tap stays unmarked until the owner answers; or leaves it alone while its load is being confirmed.
    /// </summary>
    public async Task<WhatsAppConversationalLoadTapResponse> ResolveAsync(WhatsAppContact contact, WhatsAppAssistantChoiceRow tap,
        WhatsAppMessage? message, CancellationToken ct)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var load = WhatsAppConversationalLoadReplyCodec.TryParse(tap.ReplyId, out var loadId, out var revision, out var action)
            ? await conversations.GetLoadAsync(contact.Id, loadId, ct) : null;
        // Another round is confirming this load (this very tap, or one before it): what it answers comes first.
        if (load?.State == WhatsAppConversationalLoadState.Confirming) return WhatsAppConversationalLoadTapResponse.InFlight;
        // What the chat shows of the tap (CC8-A), decided here and never deduced from the times later.
        void Record(WhatsAppLoadTapOutcome outcome) =>
            message?.RecordLoadTap(outcome, load is not null && load.Revision == revision ? load.ReceiptIssuedAtUtc : null);
        // CC-D9: with a person in charge the taps are only marked; back with the assistant, the latest summary goes on.
        if (contact.Mode != WhatsAppConversationMode.Assistant)
        {
            Record(load is { IsActive: true } ? WhatsAppLoadTapOutcome.Paused : WhatsAppLoadTapOutcome.Stale);
            return WhatsAppConversationalLoadTapResponse.Answered;
        }
        Record(load is null || revision != load.Revision || load.ReceiptSpent ? WhatsAppLoadTapOutcome.Stale : WhatsAppLoadTapOutcome.Applied);
        if (load is null) return await ReplyAsync(contact, tap, null, (culture, _) => Text("LoadReplaced", culture), ct);
        // Rule 5: another account never inherits the load, and the notice does not say what changed.
        if (contact.UserId != load.ActorUserId || contact.LinkRevision != load.LinkRevision)
        {
            if (load.EndForLink(nowUtc).IsSuccess) await replies.NoticeUnavailableAsync(contact, load.Culture, ct);
            return WhatsAppConversationalLoadTapResponse.Answered;
        }
        load.Resume();
        // CC-D8: by when the tap arrived, not when it is attended.
        if (load.IsActive && tap.OccurredAtUtc >= load.ExpiresAtUtc) load.Expire(nowUtc);
        if (load.IsFinished) return await ReplyAsync(contact, tap, load.Culture, await FinishedAsync(load, ct), ct);
        // Only the buttons of the latest summary act; one whose receipt was refused is an old one too (rule 6).
        if (revision != load.Revision || load.ReceiptSpent) return await ReplyAsync(contact, tap, load.Culture, (culture, _) => Text("LoadReplaced", culture), ct);
        if (action == WhatsAppConversationalLoadReplyCodec.Cancel)
        {
            // A confirmation that gave up may have been saved: the text does not say that nothing was.
            var uncertain = load.ReceiptUncertain;
            var form = uncertain ? null : await NameAsync(load, ct);
            load.Cancel(null, nowUtc);
            return await ReplyAsync(contact, tap, load.Culture,
                (culture, _) => uncertain ? Text("LoadCancelledUncertain", culture) : WhatsAppConversationalLoadReplyPolicy.Cancelled(form, culture), ct);
        }
        if (action == WhatsAppConversationalLoadReplyCodec.Change)
            return await ReplyAsync(contact, tap, load.Culture, (culture, _) => Text("LoadChange", culture), ct);
        return await BeginConfirmAsync(contact, tap, load, revision, nowUtc, ct);
    }

    // Step 1: access, files and the receipt. Rule 4: the person can still save from here; rule 2: a file the retention removed leaves the
    // load before it is confirmed, and the summary that showed it is an old one. A receipt whose confirmation gave up is taken again with
    // the files it sealed: the owner may have saved it, and answers that before reading any file.
    private async Task<WhatsAppConversationalLoadTapResponse> BeginConfirmAsync(WhatsAppContact contact, WhatsAppAssistantChoiceRow tap,
        WhatsAppConversationalLoad load, long revision, DateTime nowUtc, CancellationToken ct)
    {
        if (!await replies.CanConfirmAsync(contact, ct))
        {
            await replies.NoticeUnavailableAsync(contact, load.Culture, ct);
            return WhatsAppConversationalLoadTapResponse.Answered;
        }
        if (load.ReceiptUncertain)
        {
            Expect(load.BeginConfirm(revision, tap.Id, tap.WaMessageId, load.ConfirmingFiles, tap.OccurredAtUtc, nowUtc));
            return WhatsAppConversationalLoadTapResponse.Confirming;
        }
        var gone = await files.ListGoneAsync(contact.Id, load.Files, ct);
        var sealedFiles = gone.Count == 0 ? await files.SealAsync(contact.Id, load.Files, ct) : null;
        if (sealedFiles is null)
        {
            Expect(load.RemoveFiles([.. gone.Select(file => file.MessageId)], nowUtc, await LifetimeAsync(ct)));
            return await ReplyAsync(contact, tap, load.Culture, (culture, zone) => WhatsAppConversationalLoadReplyPolicy.FilesGone(gone, culture, zone), ct);
        }
        Expect(load.BeginConfirm(revision, tap.Id, tap.WaMessageId, sealedFiles, tap.OccurredAtUtc, nowUtc));
        return WhatsAppConversationalLoadTapResponse.Confirming;
    }

    /// <summary>
    /// Step 3: the number, the reason, the version it is conversed in now, or nothing to save; then the answer to the tap that confirmed,
    /// only to the account that confirmed. A person who took the conversation meanwhile finds the load paused, and the tap is not answered.
    /// </summary>
    public async Task CompleteAsync(WhatsAppContact contact, WhatsAppConversationalLoad load, WhatsAppConversationalLoadOutcome outcome, CancellationToken ct)
    {
        var tapId = load.ConfirmingTapId;
        var linked = contact.UserId == load.ActorUserId && contact.LinkRevision == load.LinkRevision;
        var reply = await SaveAsync(load, outcome, ct);
        if (contact.Mode != WhatsAppConversationMode.Assistant) load.Pause();
        if (tapId is not { } id || !linked || await replies.ReferAsync(contact, id, ct) is not ({ } row, { } context)) return;
        // CC-D10: in the version it moved to, what is new is asked, or the summary shown again; the text says it when that cannot go.
        if (outcome.Moved is { } made && load.State == WhatsAppConversationalLoadState.InProgress && load.VersionId == outcome.Move?.VersionId
            && await turns.AnswerMovedAsync(contact, row, load, outcome.ReceiptId, made, ct, context.TimeZoneId, outcome.Described)
                == WhatsAppConversationalLoadTurnResult.Answered) return;
        replies.Answer(contact, row, context, load.Culture, reply);
    }

    /// <summary>
    /// A confirmation that failed is counted; with five failures and fifteen minutes since the first it gives up: the load pauses with its
    /// values and its receipt, and the conversation goes to a person, who can discard it. True then.
    /// </summary>
    public bool RegisterFailure(WhatsAppContact contact, WhatsAppConversationalLoad load, Guid receiptId)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var failed = load.RegisterConfirmFailure(receiptId, nowUtc);
        if (failed.IsFailure || !failed.Value) return false;
        Expect(load.GiveUpConfirming(receiptId, nowUtc));
        contact.HandOff(ConfirmFailedHandoff, null, nowUtc);
        return true;
    }

    private async Task<Func<string, string, string>> SaveAsync(WhatsAppConversationalLoad load, WhatsAppConversationalLoadOutcome outcome, CancellationToken ct)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var capture = outcome.Capture;
        if (capture is { State: "Completed", RecordId: { } recordId, Number: { } number })
        {
            Expect(load.Confirm(outcome.ReceiptId, recordId, number, nowUtc));
            return (culture, _) => replies.Saved(capture.Presentation, number, culture);
        }
        // The owner could not take it now (not installed, or its storage is off): nothing was saved and the same summary can try again.
        if (capture.ErrorCode is not { } code)
        {
            Expect(load.ReturnUnsaved(outcome.ReceiptId, WhatsAppConversationalLoadErrors.OwnerUnavailable.Code, nowUtc));
            return (culture, _) => Text("LoadNotSavedNow", culture);
        }
        if (code == WhatsAppConversationalLoadService.ConversationUnavailableCode)
        {
            if (outcome.Move is not { } move)
            {
                Expect(load.EndUnavailable(outcome.ReceiptId, code, nowUtc));
                return (culture, _) => WhatsAppConversationalLoadReplyPolicy.NotSaved(code, culture);
            }
            Expect(load.MoveToVersion(outcome.ReceiptId, move.VersionId, move.Answers, move.FileTypes, code, nowUtc, await LifetimeAsync(ct)));
            return (culture, _) => Text("LoadVersionChanged", culture);
        }
        var questionFiles = load.Files.Where(file => file.FieldId == capture.RejectedFieldId).ToArray();
        Expect(load.Reject(outcome.ReceiptId, code, capture.RejectedFieldId, capture.RejectedRow, nowUtc));
        // Only the owner's refusal of a file takes it out of the load (rule 2): the copies of that question the retention removed.
        IReadOnlyList<WhatsAppConversationalLoadGoneFile> gone = questionFiles.Length == 0 ? [] : await files.ListGoneAsync(load.ContactId, questionFiles, ct);
        if (gone.Count == 0) return (culture, _) => WhatsAppConversationalLoadReplyPolicy.NotSaved(code, culture);
        Expect(load.RemoveFiles([.. gone.Select(file => file.MessageId)], nowUtc, await LifetimeAsync(ct)));
        return (culture, zone) => WhatsAppConversationalLoadReplyPolicy.FilesGone(gone, culture, zone);
    }

    // A load that ended says how it ended (its number, cancelled or expired), whatever summary the button was of, naming the form.
    private async Task<Func<string, string, string>> FinishedAsync(WhatsAppConversationalLoad load, CancellationToken ct)
    {
        if (load.State == WhatsAppConversationalLoadState.Confirmed && load.RecordNumber is { } number)
        {
            var saved = await SavedAsync(load, ct);
            return (culture, _) => replies.Saved(saved, number, culture);
        }
        if (load.ReasonCode == WhatsAppConversationalLoadService.ConversationUnavailableCode && load.State != WhatsAppConversationalLoadState.Expired)
            return (culture, _) => WhatsAppConversationalLoadReplyPolicy.NotSaved(load.ReasonCode, culture);
        var form = await NameAsync(load, ct);
        return load.State == WhatsAppConversationalLoadState.Expired
            ? (culture, _) => WhatsAppConversationalLoadReplyPolicy.Expired(load.LifetimeHours, culture, form)
            : (culture, _) => WhatsAppConversationalLoadReplyPolicy.Cancelled(form, culture);
    }

    // A tap repeated after saving says the same number; its approval, as the response is now.
    private async Task<StructuredRecordPresentation?> SavedAsync(WhatsAppConversationalLoad load, CancellationToken ct) =>
        (await forms.ListSavedAsync([load.ReceiptId], load.Culture, ct)).FirstOrDefault(saved => saved.SourceReceiptId == load.ReceiptId) is { } saved
            ? new(saved.Number, saved.AppPath, saved.State == "PendingApproval") : null;

    // As its strip says it, without reading values.
    private async Task<string?> NameAsync(WhatsAppConversationalLoad load, CancellationToken ct) =>
        (await forms.ViewAsync(new StructuredConversationViewRequest(load.DefinitionId, load.VersionId, load.ActorUserId, load.Culture,
            new Dictionary<string, string>(), new Dictionary<Guid, int>(), WithValues: false), ct))?.Form;

    // Answered here: the tap is marked by the caller.
    private async Task<WhatsAppConversationalLoadTapResponse> ReplyAsync(WhatsAppContact contact, WhatsAppAssistantChoiceRow tap, string? culture,
        Func<string, string, string> body, CancellationToken ct)
    {
        await replies.ReplyAsync(contact, tap.Id, culture, body, ct);
        return WhatsAppConversationalLoadTapResponse.Answered;
    }

    private static string Text(string key, string culture, params object[] values) => WhatsAppConversationalLoadReplyPolicy.Text(key, culture, values);

    private async Task<int> LifetimeAsync(CancellationToken ct) => (await settings.FindAsync(ct)).FlowSessionLifetimeHours;

    // The load was checked under the same lock: a refusal here is a bug, not a rule of the business.
    private static void Expect(Result result)
    {
        if (result.IsFailure) throw new InvalidOperationException("The load could not take the step: " + result.Error.Code);
    }
}
