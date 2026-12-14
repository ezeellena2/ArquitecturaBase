using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, E4 (rules 3, 4 and 7): the turn of a load in course. Preparing, outside the unit of work, asks Formularios what the proposal
/// makes of the load it was made on; applying, under the lock of the contact, takes the values in another revision and answers with fixed
/// texts: the next missing question, one at a time, or the summary with its three buttons (in up to six messages when it is long). The
/// assistant never confirms: «sí, guardalo» shows the summary again, the same revision unless its receipt was refused. Cancelling with
/// words cancels; with something else asked, the same message is interpreted again by the general turn (CC-D6); a doubt asks without
/// cancelling; another form asks to cancel this one first. It never saves.
/// </summary>
internal sealed class WhatsAppConversationalLoadTurnPolicy(IWhatsAppConversationalLoadReader loads, WhatsAppConversationalLoadReadingPolicy readings,
    IWhatsAppConversationRepository conversations, IWhatsAppAssistantRepository requests, IWhatsAppSettingsReader settings,
    IWhatsAppAssistantAgentReader agents, TimeProvider clock, IMessageOutbox outbox)
{
    /// <summary>The code of a handoff because the load went over its interpreted messages (CC-D7).</summary>
    public const string LimitCode = "loadInterpretedLimit";

    /// <summary>The code of a handoff because the person asked for a person while loading a form.</summary>
    public const string PersonCode = "loadAskedPerson";

    // The questions of files of a form (FormPhotoAnswerType and FormDocumentFileAnswerType).
    private static readonly HashSet<string> FileTypes = new(["photo", "document"], StringComparer.Ordinal);

    public static bool Handles(AssistantOperationResponse operation) => operation.State == "completed"
        && operation.Proposal?.Capability == WhatsAppAssistantAccessPolicy.LoadProposal;

    /// <summary>
    /// CC-D7: counts one more message of the load against the agent's cap (20 without an agent); false once it is reached, when the
    /// conversation goes to a person with the load in view.
    /// </summary>
    public async Task<bool> CountAsync(WhatsAppConversationalLoad load, CancellationToken ct) =>
        load.CountInterpreted((await agents.FindMainAsync(ct))?.Limits.MaxLoadInterpreted ?? WhatsAppAssistantAgentLimits.DefaultLoadInterpreted);

    /// <summary>What Formularios makes of the proposal, for the load and revision it was made on; a conflict when the load moved since.</summary>
    public async Task<Result<WhatsAppConversationalLoadTurnPlan>> PrepareAsync(WhatsAppAssistantReferenceRow reference, AssistantOperationResponse operation,
        string? said, CancellationToken ct)
    {
        if (reference.Kind != WhatsAppAssistantRequestKind.Automatic || operation.RequestId != reference.RequestId
            || operation.Proposal is not { Payload: WhatsAppConversationalLoadProposalPayload payload } proposal)
            return WhatsAppAssistantErrors.InvalidProposal;
        if (await loads.FindActiveAsync(reference.ContactId, ct) is not { State: WhatsAppConversationalLoadState.InProgress } load
            || load.LoadId != payload.LoadId || load.Revision != payload.Revision) return WhatsAppAssistantErrors.StateConflict;
        if (payload.Intent is WhatsAppConversationalLoadIntents.Cancel or WhatsAppConversationalLoadIntents.CancelAndAsk
            or WhatsAppConversationalLoadIntents.HandOff) return new WhatsAppConversationalLoadTurnPlan(proposal.Id, payload, null, new Dictionary<Guid, string>(), new HashSet<Guid>());
        // Only a change carries values: another intent reads the load as it is, and so does a change over a receipt the owner may have
        // saved, which no other revision replaces.
        IReadOnlyList<StructuredConversationChange> changes = payload.Intent == WhatsAppConversationalLoadIntents.Change && !load.ReceiptUncertain
            ? [.. payload.Changes.Select(change => new StructuredConversationChange(change.FieldId, change.Value))] : [];
        var made = await readings.ProposeAsync(load, changes, ct);
        if (made is null) return WhatsAppAssistantErrors.Unavailable;
        var heard = payload.Changes.Where(change => !string.IsNullOrWhiteSpace(change.Heard))
            .ToDictionary(change => change.FieldId, change => change.Heard!.Trim());
        // CC-D4 (decision of 2026-12-14): the words are repeated only when they are, as written, in what the person said.
        var literal = heard.Where(pair => said is not null && said.Contains(pair.Value, StringComparison.Ordinal)).Select(pair => pair.Key).ToHashSet();
        return new WhatsAppConversationalLoadTurnPlan(proposal.Id, payload, made, heard, literal, said);
    }

    /// <summary>
    /// Applies the plan under the lock of the contact and queues its fixed texts. False when the load moved since it was prepared, or
    /// the answer could not be queued: the caller finishes the reference without a reply.
    /// </summary>
    public async Task<WhatsAppConversationalLoadTurnResult> ApplyAsync(WhatsAppContact contact, WhatsAppAssistantRequest row,
        WhatsAppConversationalLoadTurnPlan plan, CancellationToken ct)
    {
        var load = await conversations.GetActiveLoadAsync(contact.Id, ct);
        if (load is null || load.Id != plan.Payload.LoadId || load.Revision != plan.Payload.Revision || load.State != WhatsAppConversationalLoadState.InProgress
            || contact.UserId != load.ActorUserId || contact.LinkRevision != load.LinkRevision || contact.WaId is null)
            return WhatsAppConversationalLoadTurnResult.Stale;
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var culture = load.Culture;
        // CC-D8: its time ran out before the retention marked it; the notice goes when the person writes again, with the sealed time.
        if (!load.ReceiptUncertain && nowUtc >= load.ExpiresAtUtc)
        {
            load.Expire(nowUtc);
            return Answer(contact, row, plan.ProposalId, [new(WhatsAppConversationalLoadReplyPolicy.Expired(load.LifetimeHours, culture))], -1);
        }
        switch (plan.Payload.Intent)
        {
            case WhatsAppConversationalLoadIntents.Cancel:
                var cancelled = Cancelled(load, nowUtc);
                return Answer(contact, row, plan.ProposalId, [new(cancelled)], -1);
            case WhatsAppConversationalLoadIntents.CancelAndAsk:
                var told = Cancelled(load, nowUtc);
                // The note goes in the last place of the load's answer, which no reply of the general turn takes.
                var note = WhatsAppAssistantRequest.CreateLoadMessage(row, Guid.CreateVersion7(), WhatsAppAssistantRequest.MaxLoadMessages - 1, nowUtc);
                requests.Add(note);
                if (Answer(contact, note, plan.ProposalId, [new(told)], -1) != WhatsAppConversationalLoadTurnResult.Answered)
                    return WhatsAppConversationalLoadTurnResult.Stale;
                // ADR 0039: the same message waits for the general turn; its contact's entry wakes up with this unit of work.
                outbox.Publish(new WhatsAppInboundPending(contact.Id));
                return WhatsAppConversationalLoadTurnResult.Reinterpret;
            case WhatsAppConversationalLoadIntents.HandOff:
                return WhatsAppConversationalLoadTurnResult.HandOff;
        }

        var made = plan.Proposal ?? throw new InvalidOperationException("A load's proposal that reads the form came without what the owner made of it.");
        var before = load.Values;
        // What the owner made of it: the values proposed or, for any intent, what the server completes (the option it starts with, what a
        // condition hides). Never over a receipt the owner may have saved.
        var changed = !load.ReceiptUncertain && !Same(before, made.Answers);
        var form = made.Reading.Form;
        var lead = plan.Payload.Intent switch
        {
            WhatsAppConversationalLoadIntents.Unsure => Text("LoadAskCancel", culture, form),
            WhatsAppConversationalLoadIntents.OtherForm => Text("LoadOtherForm", culture, form),
            // The summary as it was sealed: «Confirmar» repeats that receipt and the owner answers what it saved.
            _ when load.ReceiptUncertain => Text("LoadReceiptUncertain", culture),
            _ => NotTaken(made, culture),
        };
        var missing = Missing(made, load);
        // «Confirmar» only when nothing required is missing, files included: what is missing is asked first.
        var summary = missing.Count == 0 || load.ReceiptUncertain
            || plan.Payload.Intent is WhatsAppConversationalLoadIntents.Unsure or WhatsAppConversationalLoadIntents.OtherForm;
        var messages = summary
            ? WhatsAppConversationalLoadTextPolicy.Summary(form, lead, Lines(made, before, plan, changed), culture)
            : WhatsAppConversationalLoadTextPolicy.Missing(lead, [.. missing.Select(line => line.Label)], Ask(missing[0]), culture);
        // Checked before the load changes: an answer that does not fit its six messages leaves the load as it was, for a person.
        if (messages.Count > WhatsAppAssistantRequest.MaxLoadMessages) return WhatsAppConversationalLoadTurnResult.TooLong;
        if (changed)
        {
            Expect(load.Propose(made.Answers, load.Files, nowUtc, (await settings.FindAsync(ct)).FlowSessionLifetimeHours));
            // AB-367: «Ver la carga» marks «revisá» what this summary marks.
            load.MarkToReview([.. made.Lines.Where(line => Deduced(line, made, before, plan, changed)).Select(line => line.FieldId)]);
        }
        // «sí, guardalo»: the summary again; a refused receipt is shown again as another revision (rule 6), any other keeps its own.
        else if (load.ReceiptSpent) Expect(load.Reissue(nowUtc, (await settings.FindAsync(ct)).FlowSessionLifetimeHours));
        return Answer(contact, row, plan.ProposalId, messages, summary ? messages.Count - 1 : -1, load, carriesValues: summary || lead is not null);
    }

    private WhatsAppConversationalLoadTurnResult Answer(WhatsAppContact contact, WhatsAppAssistantRequest first, Guid proposalId,
        IReadOnlyList<WhatsAppConversationalLoadMessage> messages, int summaryButtons, WhatsAppConversationalLoad? load = null, bool carriesValues = false) =>
        Queue(contact, first, proposalId, messages, summaryButtons, load, carriesValues) ? WhatsAppConversationalLoadTurnResult.Answered : WhatsAppConversationalLoadTurnResult.Stale;

    // What the person still has to answer: the visible required questions without a value, not computed, and a question of files without
    // one of the load's.
    private static List<StructuredConversationLine> Missing(StructuredConversationProposal made, WhatsAppConversationalLoad load) =>
        [.. made.Lines.Where(line => line.Required && !line.IsComputed && line.Display is null
            && !(FileTypes.Contains(line.Type) && load.Files.Any(file => file.FieldId == line.FieldId)))];

    private static WhatsAppConversationalLoadAsk Ask(StructuredConversationLine line) => line.Type switch
    {
        _ when FileTypes.Contains(line.Type) => new(line.Label, WhatsAppConversationalLoadAskKind.File),
        "boolean" => new(line.Label, WhatsAppConversationalLoadAskKind.YesNo),
        "choice" => new(line.Label, WhatsAppConversationalLoadAskKind.Options, line.Options?.Select(option => option.Title).ToArray()),
        _ => new(line.Label, WhatsAppConversationalLoadAskKind.Text),
    };

    private static List<WhatsAppConversationalLoadLine> Lines(StructuredConversationProposal made, IReadOnlyDictionary<string, string> before,
        WhatsAppConversationalLoadTurnPlan plan, bool changed) =>
        [.. made.Lines.Select(line =>
        {
            var deduced = Deduced(line, made, before, plan, changed);
            // The words go only as the person wrote them.
            return new WhatsAppConversationalLoadLine(line.Label, line.Display, line.Section, line.IsDefault,
                Taken(line, made, before, changed) && before.ContainsKey(line.Key), deduced,
                deduced && plan.Said.Contains(line.FieldId) ? plan.Heard[line.FieldId] : null);
        })];

    private static bool Taken(StructuredConversationLine line, StructuredConversationProposal made, IReadOnlyDictionary<string, string> before,
        bool changed) => changed && made.Answers.GetValueOrDefault(line.Key) != before.GetValueOrDefault(line.Key);

    // Deduced (CC-D4): a value taken now that is not, as the summary shows it, in what the person wrote in the turn, whatever words the
    // assistant says it came from.
    private static bool Deduced(StructuredConversationLine line, StructuredConversationProposal made, IReadOnlyDictionary<string, string> before,
        WhatsAppConversationalLoadTurnPlan plan, bool changed) =>
        Taken(line, made, before, changed) && line.Display is { } shown
        && !(plan.Written is { } written && written.Contains(Normalize(shown), StringComparison.OrdinalIgnoreCase));

    private static string Normalize(string text) => text.Trim().TrimEnd('.', '!');

    // What was not taken, one line per question, with the owner's reason in the person's language.
    private static string? NotTaken(StructuredConversationProposal made, string culture)
    {
        var lines = made.Problems.Select(problem => made.Lines.FirstOrDefault(line => line.FieldId == problem.FieldId) is { } line
                && ErrorMessages.ResourceManager.GetString(problem.Code, CultureInfo.GetCultureInfo(culture)) is { Length: > 0 } reason
            ? Text("LoadNotTaken", culture, line.Label, reason) : null).OfType<string>().Distinct().ToArray();
        return lines.Length == 0 ? null : string.Join('\n', lines);
    }

    // Each message is a reference of its own after the first, as the actions of a reply, in order by milliseconds (H6). The summary's
    // buttons carry the load and its revision; the options of a question read as their titles.
    private bool Queue(WhatsAppContact contact, WhatsAppAssistantRequest first, Guid proposalId, IReadOnlyList<WhatsAppConversationalLoadMessage> messages,
        int summaryButtons, WhatsAppConversationalLoad? load = null, bool carriesValues = false)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        if (messages.Count is 0 or > WhatsAppAssistantRequest.MaxLoadMessages || contact.WaId is not { } waId) return false;
        for (var index = 0; index < messages.Count; index++)
        {
            var message = messages[index];
            var row = first;
            if (index > 0)
            {
                row = WhatsAppAssistantRequest.CreateLoadMessage(first, Guid.CreateVersion7(), index, nowUtc);
                requests.Add(row);
            }
            var requestedAtUtc = nowUtc.AddMilliseconds(index);
            IReadOnlyList<WhatsAppOutgoingQuickReply>? Ids(IReadOnlyList<string>? titles) => titles?.Select((title, place) => new WhatsAppOutgoingQuickReply(
                index == summaryButtons && load is not null
                    ? WhatsAppConversationalLoadReplyCodec.Encode(load.Id, load.Revision, place switch
                    {
                        0 => WhatsAppConversationalLoadReplyCodec.Confirm,
                        1 => WhatsAppConversationalLoadReplyCodec.Change,
                        _ => WhatsAppConversationalLoadReplyCodec.Cancel,
                    })
                    : WhatsAppConversationalLoadReplyCodec.AnswerPrefix + (load?.Id ?? Guid.Empty).ToString("N") + ":" + (load?.Revision ?? 0).ToString(CultureInfo.InvariantCulture) + ":"
                        + place.ToString(CultureInfo.InvariantCulture), title, 0)).ToArray();
            var outgoing = message switch
            {
                { Rows: { } rows, ListButton: { } button } => WhatsAppOutgoingMessage.CreateAssistantList(row.SubjectUserId, contact.Id, row.RequestId,
                    message.Body, button, Ids(rows)!, requestedAtUtc, contact.LinkRevision, waId, row.ModeRevision),
                { Buttons: { } buttons } => WhatsAppOutgoingMessage.CreateAssistantQuickReplies(row.SubjectUserId, contact.Id, row.RequestId,
                    message.Body, Ids(buttons)!, requestedAtUtc, contact.LinkRevision, waId, row.ModeRevision),
                _ => WhatsAppOutgoingMessage.CreateAssistantText(row.SubjectUserId, contact.Id, row.RequestId, message.Body, requestedAtUtc,
                    contact.LinkRevision, waId, row.ModeRevision),
            };
            var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.RequestId.ToString("N") + proposalId.ToString("N"))));
            if (!row.Ready(proposalId, null, nowUtc) || !row.Accept(outgoing.Id, fingerprint, null, nowUtc))
                throw new InvalidOperationException("A checked answer of a load could not be accepted.");
            // AB-367: the chat shows what says values of the form only with formrecords.read.
            if (carriesValues) outgoing.CarryLoadValues();
            conversations.Add(outgoing);
        }
        return true;
    }

    private static bool Same(IReadOnlyDictionary<string, string> left, IReadOnlyDictionary<string, string> right) =>
        left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && value == pair.Value);

    private static string Text(string key, string culture, params object[] values) => WhatsAppConversationalLoadReplyPolicy.Text(key, culture, values);

    // Cancelled with words. A confirmation that gave up may have been saved, so the text does not say that nothing was.
    private static string Cancelled(WhatsAppConversationalLoad load, DateTime nowUtc)
    {
        var uncertain = load.ReceiptUncertain;
        Expect(load.Cancel(null, nowUtc));
        return Text(uncertain ? "LoadCancelledUncertain" : "LoadCancelled", load.Culture);
    }

    // The load was read under the same lock: a refusal here is a bug, not a rule of the business.
    private static void Expect(Result result)
    {
        if (result.IsFailure) throw new InvalidOperationException("The load could not take the step: " + result.Error.Code);
    }
}

/// <summary>
/// What applying a load's turn left: answered, nothing (the load moved), the same message for the general turn, a person, or an answer
/// longer than its six messages, which a person takes too.
/// </summary>
internal enum WhatsAppConversationalLoadTurnResult { Answered, Stale, Reinterpret, HandOff, TooLong }
