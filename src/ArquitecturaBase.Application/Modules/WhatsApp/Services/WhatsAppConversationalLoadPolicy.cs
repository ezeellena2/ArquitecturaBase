using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338: what a tap does with its load, and what the owner's answer does with it, in the unit of work of
/// <see cref="WhatsAppConversationalLoadStateService"/> and under its lock of the contact. It never saves nor marks.
/// </summary>
internal sealed class WhatsAppConversationalLoadPolicy(IWhatsAppConversationRepository conversations, IWhatsAppSettingsReader settings,
    WhatsAppConversationalLoadReplyPolicy replies, WhatsAppConversationalLoadFilePolicy files, TimeProvider clock)
{
    /// <summary>
    /// Answers the tap here, or, for «Confirmar» of the latest summary, takes the receipt of its revision (step 1 of confirming) and says
    /// so: the tap stays unmarked until the owner answers.
    /// </summary>
    public async Task<bool> ResolveAsync(WhatsAppContact contact, WhatsAppAssistantChoiceRow tap, CancellationToken ct)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var load = WhatsAppConversationalLoadReplyCodec.TryParse(tap.ReplyId, out var loadId, out var revision, out var action)
            ? await conversations.GetLoadAsync(loadId, ct) : null;
        // CC-D9: with a person in charge the taps are only marked; back with the assistant, the latest summary goes on.
        if (contact.Mode != WhatsAppConversationMode.Assistant) return false;
        if (load is null || load.ContactId != contact.Id) return await ReplyAsync(contact, tap, context => Text("LoadReplaced", context), ct);
        // Rule 5: another account never inherits the load, and the notice does not say what changed.
        if (contact.UserId != load.ActorUserId || contact.LinkRevision != load.LinkRevision)
        {
            load.EndForLink(nowUtc);
            await replies.NoticeUnavailableAsync(contact, load.Culture, ct);
            return false;
        }
        load.Resume();
        // CC-D8: the person comes back after the sealed time (also once the retention expired it), so the notice names it.
        if (load.Expire(nowUtc) || load.State == WhatsAppConversationalLoadState.Expired && revision == load.Revision)
            return await ReplyAsync(contact, tap, context => WhatsAppConversationalLoadReplyPolicy.Expired(load.LifetimeHours, context.Culture), ct);
        // A confirmation already taken wins over «Cambiar algo» and «Cancelar», and a repeated tap gives the same number (rule 4).
        if (load.State == WhatsAppConversationalLoadState.Confirmed && revision == load.Revision && load.RecordNumber is { } number)
            return await ReplyAsync(contact, tap, context => Saved(number, context), ct);
        if (load.State != WhatsAppConversationalLoadState.InProgress || revision != load.Revision)
            return await ReplyAsync(contact, tap, context => Text("LoadReplaced", context), ct);
        if (action == WhatsAppConversationalLoadReplyCodec.Cancel)
        {
            load.Cancel(null, nowUtc);
            return await ReplyAsync(contact, tap, context => Text("LoadCancelled", context), ct);
        }
        if (action == WhatsAppConversationalLoadReplyCodec.Change) return await ReplyAsync(contact, tap, context => Text("LoadChange", context), ct);
        // Rule 2: a file the retention removed leaves the load before it is confirmed; the summary that showed it is an old one.
        var gone = await files.ListGoneAsync(contact.Id, load.Files, ct);
        if (gone.Count > 0)
        {
            Expect(load.RemoveFiles([.. gone.Select(file => file.MessageId)], nowUtc, await LifetimeAsync(ct)));
            return await ReplyAsync(contact, tap, context => WhatsAppConversationalLoadReplyPolicy.FilesGone(gone, context), ct);
        }
        Expect(load.BeginConfirm(revision, tap.Id, tap.WaMessageId, nowUtc));
        return true;
    }

    /// <summary>
    /// Step 3: the number, the reason, the version it is conversed in now, or nothing to save; then the answer to the tap that confirmed.
    /// A person who took the conversation meanwhile finds the load paused, and the tap is not answered.
    /// </summary>
    public async Task CompleteAsync(WhatsAppContact contact, WhatsAppConversationalLoad load, WhatsAppConversationalLoadOutcome outcome, CancellationToken ct)
    {
        var tapId = load.ConfirmingTapId;
        var reply = await SaveAsync(load, outcome, ct);
        if (contact.Mode != WhatsAppConversationMode.Assistant) load.Pause();
        if (tapId is { } id) await replies.ReplyAsync(contact, id, reply, ct);
    }

    private async Task<Func<AssistantChannelContext, string>> SaveAsync(WhatsAppConversationalLoad load, WhatsAppConversationalLoadOutcome outcome,
        CancellationToken ct)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        if (outcome.MissingFiles.Count > 0)
        {
            Expect(load.Reject(outcome.ReceiptId, WhatsAppConversationalLoadErrors.FileUnavailable.Code, null, null, nowUtc));
            var gone = await files.DescribeAsync(load.ContactId, outcome.MissingFiles, ct);
            Expect(load.RemoveFiles([.. outcome.MissingFiles.Select(file => file.MessageId)], nowUtc, await LifetimeAsync(ct)));
            return context => WhatsAppConversationalLoadReplyPolicy.FilesGone(gone, context);
        }
        var capture = outcome.Capture ?? throw new InvalidOperationException("A load's confirmation completed without the owner's answer.");
        if (capture is { State: "Completed", RecordId: { } recordId, Number: { } number })
        {
            Expect(load.Confirm(outcome.ReceiptId, recordId, number, nowUtc));
            return context => Saved(number, context);
        }
        var code = capture.ErrorCode ?? WhatsAppConversationalLoadErrors.InvalidValues.Code;
        if (code == WhatsAppConversationalLoadService.ConversationUnavailableCode)
        {
            if (outcome.Move is not { } move)
            {
                Expect(load.EndUnavailable(outcome.ReceiptId, code, nowUtc));
                return context => WhatsAppConversationalLoadReplyPolicy.NotSaved(code, context.Culture);
            }
            Expect(load.MoveToVersion(outcome.ReceiptId, move.VersionId, move.Answers, move.FileFieldIds, code, nowUtc, await LifetimeAsync(ct)));
            return context => Text("LoadVersionChanged", context);
        }
        Expect(load.Reject(outcome.ReceiptId, code, capture.RejectedFieldId, capture.RejectedRow, nowUtc));
        return context => WhatsAppConversationalLoadReplyPolicy.NotSaved(code, context.Culture);
    }

    // Answered here: the tap is marked by the caller.
    private async Task<bool> ReplyAsync(WhatsAppContact contact, WhatsAppAssistantChoiceRow tap,
        Func<AssistantChannelContext, string> body, CancellationToken ct)
    {
        await replies.ReplyAsync(contact, tap.Id, body, ct);
        return false;
    }

    // The number of a response is an identifier: it goes as text, without thousands.
    private static string Saved(long number, AssistantChannelContext context) =>
        Text("LoadSaved", context, number.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static string Text(string key, AssistantChannelContext context, params object[] values) =>
        WhatsAppConversationalLoadReplyPolicy.Text(key, context.Culture, values);

    private async Task<int> LifetimeAsync(CancellationToken ct) => (await settings.FindAsync(ct)).FlowSessionLifetimeHours;

    // The load was checked under the same lock: a refusal here is a bug, not a rule of the business.
    private static void Expect(Result result)
    {
        if (result.IsFailure) throw new InvalidOperationException("The load could not take the step: " + result.Error.Code);
    }
}
