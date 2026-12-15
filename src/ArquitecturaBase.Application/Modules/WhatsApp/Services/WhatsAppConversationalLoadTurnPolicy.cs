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
    WhatsAppConversationalLoadOutcomePolicy outcomes, IWhatsAppConversationRepository conversations, IWhatsAppAssistantRepository requests,
    TimeProvider clock, IMessageOutbox outbox)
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
    public Task<bool> CountAsync(WhatsAppConversationalLoad load, CancellationToken ct) => outcomes.CountInterpretedAsync(load, ct);

    /// <summary>ADR 0039: wakes the contact's inbound queue when another message or file of the burst still waits behind this turn.</summary>
    public void Wake(Guid contactId) => outbox.Publish(new WhatsAppInboundPending(contactId));

    /// <summary>Rule 1: whether the linked account still holds the permission to create responses.</summary>
    public Task<bool> CanCreateAsync(Guid actorUserId, CancellationToken ct) => outcomes.CanCreateAsync(actorUserId, ct);

    /// <summary>What Formularios makes of the proposal, for the load and revision it was made on; a conflict when the load moved since.</summary>
    public async Task<Result<WhatsAppConversationalLoadTurnPlan>> PrepareAsync(WhatsAppAssistantReferenceRow reference, AssistantOperationResponse operation,
        string? said, CancellationToken ct, WhatsAppAssistantDocumentRow? file = null)
    {
        if (reference.Kind != WhatsAppAssistantRequestKind.Automatic || operation.RequestId != reference.RequestId
            || operation.Proposal is not { Payload: WhatsAppConversationalLoadProposalPayload payload } proposal)
            return WhatsAppAssistantErrors.InvalidProposal;
        if (await loads.FindActiveAsync(reference.ContactId, ct) is not { State: WhatsAppConversationalLoadState.InProgress } load
            || load.LoadId != payload.LoadId || load.Revision != payload.Revision
            || load.ActorUserId != reference.SubjectUserId || load.LinkRevision != reference.LinkRevision)
            return WhatsAppAssistantErrors.StateConflict;
        // Cancelling names the form (B3), which only its owner knows; a person needs nothing of it.
        if (payload.Intent is WhatsAppConversationalLoadIntents.Cancel or WhatsAppConversationalLoadIntents.CancelAndAsk
            or WhatsAppConversationalLoadIntents.HandOff)
            return new WhatsAppConversationalLoadTurnPlan(proposal.Id, payload, null, new Dictionary<Guid, string>(), new HashSet<Guid>())
            {
                Form = payload.Intent == WhatsAppConversationalLoadIntents.HandOff ? null : await readings.NameAsync(load, ct),
            };
        var (described, retained, keptFiles, gone) = await InspectFilesAsync(load, file?.MessageId, ct);
        var workingLoad = load with { Files = keptFiles };
        // Only a change carries values: another intent reads the load as it is, and so does a change over a receipt the owner may have
        // saved, which no other revision replaces.
        IReadOnlyList<StructuredConversationChange> changes = payload.Intent == WhatsAppConversationalLoadIntents.Change && !load.ReceiptUncertain
            ? [.. payload.Changes.Select(change => new StructuredConversationChange(change.FieldId, change.Value))] : [];
        var made = await readings.ProposeAsync(workingLoad, changes, ct);
        if (made is null) return WhatsAppAssistantErrors.Unavailable;
        // E5: a file that was read and a value the person did not write: it came from the file, so it is not taken without the yes.
        var zone = WhatsAppAssistantSuggestionPolicy.Context(reference).TimeZoneId;
        var fileRetained = file is not null && retained.Contains(file.MessageId);
        var offered = fileRetained && file is { ReadingJson.Length: > 0 } && changes.Count > 0
            ? made.Lines.Where(line => !line.IsComputed
                && changes.Any(change => change.FieldId == line.FieldId && change.Value is not null)
                && !made.Problems.Any(problem => problem.FieldId == line.FieldId)
                && made.Answers.GetValueOrDefault(line.Key) != load.Values.GetValueOrDefault(line.Key)
                && line.Display is { } shown
                && !SaidContainsValue(said, shown)).ToArray()
            : [];
        if (offered.Length > 0)
        {
            made = await readings.ProposeAsync(workingLoad, [.. changes.Where(change => offered.All(line => line.FieldId != change.FieldId))], ct);
            if (made is null) return WhatsAppAssistantErrors.Unavailable;
        }
        var questions = WhatsAppConversationalLoadFileStepPolicy.Questions(made);
        var visibleFiles = load.ReceiptUncertain ? load.Files : NormalizeFiles(keptFiles, questions);
        WhatsAppConversationalLoadFileStep? step = null;
        if (!load.ReceiptUncertain)
        {
            if (payload.Intent == WhatsAppConversationalLoadIntents.RemoveFile)
            {
                step = WhatsAppConversationalLoadFileStepPolicy.Remove(payload.File, made.Reading.Form, questions, visibleFiles, described,
                    load.Culture, zone);
                if (step.Pending is null
                    && load.Pending is { Kind: WhatsAppConversationalLoadPendingKind.Room or WhatsAppConversationalLoadPendingKind.Replace,
                        Choices: [var waitingFieldId, ..], MessageId: { } waitingId }
                    && visibleFiles.Count(kept => kept.FieldId == waitingFieldId) > step.Files.Count(kept => kept.FieldId == waitingFieldId))
                {
                    if (!retained.Contains(waitingId))
                    {
                        if (gone.All(item => item.MessageId != waitingId) && described.TryGetValue(waitingId, out var goneWaiting))
                            gone.Add(goneWaiting);
                    }
                    else if (questions.FirstOrDefault(candidate => candidate.FieldId == waitingFieldId) is { } targetQuestion
                        && step.Files.Count(kept => kept.FieldId == waitingFieldId) < targetQuestion.MaxFiles
                        && step.Files.Count < WhatsAppConversationalLoad.MaxFiles
                        && described.TryGetValue(waitingId, out var arrivedWaiting))
                    {
                        var attached = WhatsAppConversationalLoadFilePolicy.Attach(step.Files, targetQuestion.FieldId, targetQuestion.Type, waitingId);
                        var attachedLead = WhatsAppConversationalLoadTextPolicy.Attached(targetQuestion, arrivedWaiting.IsPhoto,
                            attached.Count(kept => kept.FieldId == targetQuestion.FieldId), load.Culture);
                        step = new(attached, null, string.IsNullOrEmpty(step.Lead) ? attachedLead : step.Lead + " " + attachedLead, null);
                    }
                }
            }
            else if (file is not null && payload.Intent is WhatsAppConversationalLoadIntents.Change or WhatsAppConversationalLoadIntents.Confirm)
            {
                if (!fileRetained)
                {
                    if (gone.All(item => item.MessageId != file.MessageId) && described.TryGetValue(file.MessageId, out var goneIncoming))
                        gone.Add(goneIncoming);
                    step = new(visibleFiles, null, null, null);
                }
                else
                {
                    step = WhatsAppConversationalLoadFileStepPolicy.Arrive(described[file.MessageId], made.Reading.Form, questions, visibleFiles,
                        described, load.Culture, zone);
                }
            }
            else if (!visibleFiles.SequenceEqual(load.Files))
            {
                step = new(visibleFiles, null, null, null);
            }
        }
        if (!load.ReceiptUncertain && offered.Length > 0 && file is not null && fileRetained)
        {
            step ??= new(visibleFiles, null, null, null);
            if (step is { Pending: null } arrived)
                step = arrived with
                {
                    Lead = null,
                    Pending = new(WhatsAppConversationalLoadPendingKind.Use, file.MessageId, [],
                        offered.ToDictionary(line => line.FieldId, line => changes.First(change => change.FieldId == line.FieldId).Value!)),
                    Question = WhatsAppConversationalLoadTextPolicy.AskUse(arrived.Lead, [.. offered.Select(line => (line.Label, line.Display!))], load.Culture),
                };
        }
        var heard = payload.Changes.Where(change => !string.IsNullOrWhiteSpace(change.Heard))
            .ToDictionary(change => change.FieldId, change => change.Heard!.Trim());
        // CC-D4 (decision of 2026-12-14): the words are repeated only when they are, as written, in what the person said.
        var literal = heard.Where(pair => said is not null && said.Contains(pair.Value, StringComparison.Ordinal)).Select(pair => pair.Key).ToHashSet();
        return new WhatsAppConversationalLoadTurnPlan(proposal.Id, payload, made, heard, literal, said)
            { Form = made.Reading.Form, FileStep = step, Described = described, Gone = gone, TimeZoneId = zone };
    }

    /// <summary>
    /// E5: a photo or a document that came alone and was not read, decoded by the server without the model and without counting it among
    /// the interpreted: it is attached to its question, or what is asked about it is asked.
    /// </summary>
    public async Task<Result<WhatsAppConversationalLoadTurnPlan>> PrepareFileAsync(WhatsAppAssistantReferenceRow reference, WhatsAppAssistantDocumentRow file,
        CancellationToken ct)
    {
        if (await loads.FindActiveAsync(reference.ContactId, ct) is not { State: WhatsAppConversationalLoadState.InProgress } load
            || load.ActorUserId != reference.SubjectUserId || load.LinkRevision != reference.LinkRevision)
            return WhatsAppAssistantErrors.StateConflict;
        var (described, retained, keptFiles, gone) = await InspectFilesAsync(load, file.MessageId, ct);
        var made = await readings.ProposeAsync(load with { Files = keptFiles }, [], ct);
        if (made is null) return WhatsAppAssistantErrors.Unavailable;
        var zone = WhatsAppAssistantSuggestionPolicy.Context(reference).TimeZoneId;
        var questions = WhatsAppConversationalLoadFileStepPolicy.Questions(made);
        var visibleFiles = load.ReceiptUncertain ? load.Files : NormalizeFiles(keptFiles, questions);
        WhatsAppConversationalLoadFileStep? step = null;
        if (!load.ReceiptUncertain)
        {
            if (!retained.Contains(file.MessageId))
            {
                if (gone.All(item => item.MessageId != file.MessageId) && described.TryGetValue(file.MessageId, out var goneIncoming))
                    gone.Add(goneIncoming);
                step = new(visibleFiles, null, null, null);
            }
            else
            {
                step = WhatsAppConversationalLoadFileStepPolicy.Arrive(described[file.MessageId], made.Reading.Form, questions, visibleFiles,
                    described, load.Culture, zone);
            }
        }
        return new WhatsAppConversationalLoadTurnPlan(reference.RequestId, new(load.LoadId, load.Revision, WhatsAppConversationalLoadIntents.Change, []),
            made, new Dictionary<Guid, string>(), new HashSet<Guid>())
            { Form = made.Reading.Form, FileStep = step, Described = described, Gone = gone, TimeZoneId = zone };
    }

    // How the load's files, and the one that came, are named: by their messages, outside any unit of work.
    private Task<IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile>> DescribeAsync(WhatsAppConversationalLoadRow load, Guid? arrived,
        CancellationToken ct) => readings.DescribeAsync(load, arrived, ct);

    private async Task<(IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile> Described, IReadOnlySet<Guid> Retained,
        IReadOnlyList<WhatsAppConversationalLoadFile> Kept, List<WhatsAppConversationalLoadGoneFile> Gone)> InspectFilesAsync(
        WhatsAppConversationalLoadRow load, Guid? extraMessageId, CancellationToken ct)
    {
        var checkIds = load.Files.Select(file => file.MessageId)
            .Append(extraMessageId ?? Guid.Empty)
            .Append(load.Pending?.MessageId ?? Guid.Empty)
            .Where(id => id != Guid.Empty)
            .Distinct()
            .ToArray();
        if (checkIds.Length == 0)
            return (new Dictionary<Guid, WhatsAppConversationalLoadGoneFile>(), new HashSet<Guid>(), load.Files, []);
        var described = await DescribeAsync(load, extraMessageId ?? load.Pending?.MessageId, ct);
        if (load.Pending?.MessageId is { } pendingId && extraMessageId is not null && pendingId != extraMessageId && !described.ContainsKey(pendingId))
        {
            var merged = new Dictionary<Guid, WhatsAppConversationalLoadGoneFile>(described);
            foreach (var pair in await DescribeAsync(load, pendingId, ct)) merged[pair.Key] = pair.Value;
            described = merged;
        }
        var cutoffUtc = clock.GetUtcNow().UtcDateTime.AddDays(-(await outcomes.FindSettingsAsync(ct)).MessageRetentionDays);
        var retained = await readings.ListRetainedAsync(load.ContactId, checkIds, cutoffUtc, ct);
        if (load.ReceiptUncertain) return (described, retained, load.Files, []);
        var gone = load.Files.Where(file => !retained.Contains(file.MessageId)).Select(file => described[file.MessageId]).ToList();
        var kept = gone.Count == 0 ? load.Files : Reindex(load.Files.Where(file => retained.Contains(file.MessageId)));
        return (described, retained, kept, gone);
    }

    /// <summary>
    /// The tap on an option of the missing question (<c>FORM_LOAD_ANSWER:{load}:{revision}:{place}</c>), decoded by the server without
    /// the model, outside the unit of work, as a change taken as written. The id needs no question nor value: the revision fixes the
    /// load's values and version (a move of version is another revision), so the question asked is the first one missing with them, as
    /// Formularios reads it again, and the value is the option of that place. What the revision does not fix, an option of a catalog
    /// deactivated or reordered since, changes the title in that place, which is compared with the title tapped. A tap of another
    /// revision, of a load that ended or with another title is an old button (<see cref="WhatsAppAssistantErrors.StateConflict"/>).
    /// </summary>
    public async Task<Result<WhatsAppConversationalLoadTurnPlan>> PrepareAnswerAsync(WhatsAppAssistantReferenceRow reference, string? replyId, string? title,
        CancellationToken ct)
    {
        if (!WhatsAppConversationalLoadReplyCodec.TryParseAnswer(replyId, out var loadId, out var revision, out var fieldHash, out var place)
            || await loads.FindActiveAsync(reference.ContactId, ct) is not { State: WhatsAppConversationalLoadState.InProgress, ReceiptUncertain: false } load
            || load.LoadId != loadId || load.Revision != revision
            || load.ActorUserId != reference.SubjectUserId || load.LinkRevision != reference.LinkRevision)
            return WhatsAppAssistantErrors.StateConflict;
        var zone = WhatsAppAssistantSuggestionPolicy.Context(reference).TimeZoneId;
        var (described, retained, keptFiles, gone) = await InspectFilesAsync(load, null, ct);
        var asked = await readings.ProposeAsync(load with { Files = keptFiles }, [], ct);
        if (asked is null) return WhatsAppAssistantErrors.Unavailable;
        // E5: the revision asked about a file; the tap answers that, read against it.
        if (load.Pending is { } pending)
        {
            if (fieldHash != WhatsAppConversationalLoadReplyCodec.FieldHash(Guid.Empty)) return WhatsAppAssistantErrors.StateConflict;
            return await AnswerFileAsync(reference, load, asked, pending, place, title, zone, described, retained, keptFiles, gone, ct);
        }
        if (Missing(asked, keptFiles) is not [var line, ..]
            || fieldHash != WhatsAppConversationalLoadReplyCodec.FieldHash(line.FieldId)
            || Ask(line, asked) is not { Kind: WhatsAppConversationalLoadAskKind.YesNo or WhatsAppConversationalLoadAskKind.Options } ask)
            return WhatsAppAssistantErrors.StateConflict;
        IReadOnlyList<string> titles = ask.Kind == WhatsAppConversationalLoadAskKind.YesNo
            ? [Text("LoadYes", load.Culture), Text("LoadNo", load.Culture)] : ask.Options ?? [];
        if (place < 0 || place >= titles.Count || titles[place] != title) return WhatsAppAssistantErrors.StateConflict;
        var value = ask.Kind == WhatsAppConversationalLoadAskKind.YesNo ? place == 0 ? "true" : "false" : line.Options![place].Id.ToString("D");
        var made = await readings.ProposeAsync(load with { Files = keptFiles }, [new StructuredConversationChange(line.FieldId, value)], ct);
        if (made is null) return WhatsAppAssistantErrors.Unavailable;
        var visibleFiles = NormalizeFiles(keptFiles, WhatsAppConversationalLoadFileStepPolicy.Questions(made));
        var step = !visibleFiles.SequenceEqual(load.Files) ? new WhatsAppConversationalLoadFileStep(visibleFiles, null, null, null) : null;
        // What the person chose is what was written: the value goes without «(revisá)».
        return new WhatsAppConversationalLoadTurnPlan(reference.RequestId, new(load.LoadId, load.Revision, WhatsAppConversationalLoadIntents.Change, []),
            made, new Dictionary<Guid, string>(), new HashSet<Guid>(), made.Lines.FirstOrDefault(shown => shown.FieldId == line.FieldId)?.Display)
            { Form = made.Reading.Form, FileStep = step, Described = described, Gone = gone, TimeZoneId = zone };
    }

    /// <summary>Outside the unit of work, prepares what an outdated or changed <c>FORM_LOAD_ANSWER:</c> tap needs to answer accurately.</summary>
    public async Task<WhatsAppConversationalLoadReplacedAnswer> PrepareReplacedAnswerAsync(WhatsAppAssistantReferenceRow reference, string? replyId,
        CancellationToken ct)
    {
        var parsed = WhatsAppConversationalLoadReplyCodec.TryParseAnswer(replyId, out var tappedLoadId, out var tappedRevision, out var fieldHash, out _);
        var active = await loads.FindActiveAsync(reference.ContactId, ct);
        if (active is null || active.ActorUserId != reference.SubjectUserId || active.LinkRevision != reference.LinkRevision)
            return new(parsed ? tappedLoadId : null, tappedRevision, fieldHash, null);
        var zone = WhatsAppAssistantSuggestionPolicy.Context(reference).TimeZoneId;
        if (active.ReceiptUncertain)
        {
            var (described, _, _, _) = await InspectFilesAsync(active, null, ct);
            var made = await readings.ProposeAsync(active, [], ct);
            var plan = made is null ? null : new WhatsAppConversationalLoadTurnPlan(reference.RequestId,
                new(active.LoadId, active.Revision, WhatsAppConversationalLoadIntents.Confirm, []),
                made, new Dictionary<Guid, string>(), new HashSet<Guid>())
                { Form = made.Reading.Form, Described = described, TimeZoneId = zone };
            return new(parsed ? tappedLoadId : null, tappedRevision, fieldHash, plan);
        }
        if (parsed && active.LoadId == tappedLoadId && active.Revision == tappedRevision && active.Pending is null
            && active.State == WhatsAppConversationalLoadState.InProgress)
        {
            var (described, _, keptFiles, gone) = await InspectFilesAsync(active, null, ct);
            var made = await readings.ProposeAsync(active with { Files = keptFiles }, [], ct);
            if (made is not null && Missing(made, keptFiles) is [var currentLine, ..]
                && WhatsAppConversationalLoadReplyCodec.FieldHash(currentLine.FieldId) == fieldHash)
            {
                var visibleFiles = NormalizeFiles(keptFiles, WhatsAppConversationalLoadFileStepPolicy.Questions(made));
                var step = !visibleFiles.SequenceEqual(active.Files) ? new WhatsAppConversationalLoadFileStep(visibleFiles, null, null, null) : null;
                var plan = new WhatsAppConversationalLoadTurnPlan(reference.RequestId,
                    new(active.LoadId, active.Revision, WhatsAppConversationalLoadIntents.Change, []),
                    made, new Dictionary<Guid, string>(), new HashSet<Guid>())
                    { Form = made.Reading.Form, FileStep = step, Described = described, Gone = gone, TimeZoneId = zone };
                return new(tappedLoadId, tappedRevision, fieldHash, plan);
            }
        }
        return new(parsed ? tappedLoadId : null, tappedRevision, fieldHash, null);
    }

    /// <summary>Outside the unit of work, prepares the active load's state when a form offer arrives while another load is already active.</summary>
    public async Task<WhatsAppConversationalLoadTurnPlan?> PrepareExistingActiveAsync(Guid contactId, WhatsAppAssistantReferenceRow reference,
        Guid proposalId, CancellationToken ct)
    {
        if (await loads.FindActiveAsync(contactId, ct) is not { } active
            || active.ActorUserId != reference.SubjectUserId || active.LinkRevision != reference.LinkRevision)
            return null;
        var (described, _, keptFiles, gone) = await InspectFilesAsync(active, null, ct);
        var made = await readings.ProposeAsync(active with { Files = keptFiles }, [], ct);
        if (made is null) return null;
        var zone = WhatsAppAssistantSuggestionPolicy.Context(reference).TimeZoneId;
        var visibleFiles = active.ReceiptUncertain ? active.Files : NormalizeFiles(keptFiles, WhatsAppConversationalLoadFileStepPolicy.Questions(made));
        var step = !active.ReceiptUncertain && !visibleFiles.SequenceEqual(active.Files)
            ? new WhatsAppConversationalLoadFileStep(visibleFiles, null, null, null) : null;
        return new WhatsAppConversationalLoadTurnPlan(proposalId,
            new(active.LoadId, active.Revision, WhatsAppConversationalLoadIntents.OtherForm, []),
            made, new Dictionary<Guid, string>(), new HashSet<Guid>())
            { Form = made.Reading.Form, FileStep = step, Described = described, Gone = gone, TimeZoneId = zone };
    }

    // E5: what the tap on an option of what the revision asked about a file does; using what a file said takes its values as written.
    private async Task<Result<WhatsAppConversationalLoadTurnPlan>> AnswerFileAsync(WhatsAppAssistantReferenceRow reference, WhatsAppConversationalLoadRow load,
        StructuredConversationProposal asked, WhatsAppConversationalLoadPending pending, int place, string? title, string zone,
        IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile> described, IReadOnlySet<Guid> retained,
        IReadOnlyList<WhatsAppConversationalLoadFile> keptFiles, List<WhatsAppConversationalLoadGoneFile> gone, CancellationToken ct)
    {
        var askedQuestions = WhatsAppConversationalLoadFileStepPolicy.Questions(asked);
        var options = WhatsAppConversationalLoadFileStepPolicy.Options(pending, askedQuestions, load.Files, described, load.Culture, zone);
        if (place < 0 || place >= options.Count || options[place] != title) return WhatsAppAssistantErrors.StateConflict;
        if (pending.Kind is WhatsAppConversationalLoadPendingKind.Question or WhatsAppConversationalLoadPendingKind.Replace
                or WhatsAppConversationalLoadPendingKind.Room
            && pending.MessageId is { } pendingId && !retained.Contains(pendingId))
        {
            if (gone.All(item => item.MessageId != pendingId) && described.TryGetValue(pendingId, out var gonePending))
                gone.Add(gonePending);
            var refreshed = !keptFiles.SequenceEqual(load.Files) ? await readings.ProposeAsync(load with { Files = keptFiles }, [], ct) : asked;
            if (refreshed is null) return WhatsAppAssistantErrors.Unavailable;
            var visible = NormalizeFiles(keptFiles, WhatsAppConversationalLoadFileStepPolicy.Questions(refreshed));
            return new WhatsAppConversationalLoadTurnPlan(reference.RequestId, new(load.LoadId, load.Revision, WhatsAppConversationalLoadIntents.Change, []),
                refreshed, new Dictionary<Guid, string>(), new HashSet<Guid>())
                { Form = refreshed.Reading.Form, FileStep = new(visible, null, null, null), Described = described, Gone = gone, TimeZoneId = zone };
        }
        if (pending.Kind == WhatsAppConversationalLoadPendingKind.Remove && !retained.Contains(pending.Choices[place]))
        {
            var refreshed = await readings.ProposeAsync(load with { Files = keptFiles }, [], ct);
            if (refreshed is null) return WhatsAppAssistantErrors.Unavailable;
            var visible = NormalizeFiles(keptFiles, WhatsAppConversationalLoadFileStepPolicy.Questions(refreshed));
            return new WhatsAppConversationalLoadTurnPlan(reference.RequestId, new(load.LoadId, load.Revision, WhatsAppConversationalLoadIntents.Change, []),
                refreshed, new Dictionary<Guid, string>(), new HashSet<Guid>())
                { Form = refreshed.Reading.Form, FileStep = new(visible, null, null, null), Described = described, Gone = gone, TimeZoneId = zone };
        }
        var step = WhatsAppConversationalLoadFileStepPolicy.Answer(pending, place, title, asked.Reading.Form, askedQuestions,
            load.Files, described, load.Culture, zone);
        if (step is null) return WhatsAppAssistantErrors.StateConflict;
        var keptAfterStep = Reindex(step.Files.Where(file => retained.Contains(file.MessageId)));
        var made = step.Use is { } use
            ? await readings.ProposeAsync(load with { Files = keptAfterStep }, [.. use.Select(value => new StructuredConversationChange(value.Key, value.Value))], ct)
            : !keptAfterStep.SequenceEqual(load.Files) ? await readings.ProposeAsync(load with { Files = keptAfterStep }, [], ct) : asked;
        if (made is null) return WhatsAppAssistantErrors.Unavailable;
        var normalizedFiles = NormalizeFiles(keptAfterStep, WhatsAppConversationalLoadFileStepPolicy.Questions(made));
        return new WhatsAppConversationalLoadTurnPlan(reference.RequestId, new(load.LoadId, load.Revision, WhatsAppConversationalLoadIntents.Change, []),
            made, new Dictionary<Guid, string>(), new HashSet<Guid>(), string.Join('\n', made.Lines.Select(line => line.Display)))
            { Form = made.Reading.Form, FileStep = step with { Files = normalizedFiles, Use = null }, Described = described, Gone = gone, TimeZoneId = zone };
    }

    /// <summary>An old button of a load's missing question: current question when option title changed, uncertain summary, finished text, or replaced.</summary>
    public async Task<WhatsAppConversationalLoadTurnResult> AnswerReplacedAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, string culture,
        CancellationToken ct, WhatsAppConversationalLoadReplacedAnswer? replaced = null)
    {
        var active = await conversations.GetActiveLoadAsync(contact.Id, ct);
        if (contact.UserId is not { } actor || !await CanCreateAsync(actor, ct))
            return await AnswerAsync(contact, row, row.RequestId, [new(Text("LoadUnavailable", active?.Culture ?? culture))], -1, ct);
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        if (active is not null && (active.ActorUserId != actor || active.LinkRevision != contact.LinkRevision))
        {
            active.EndForLink(nowUtc);
            active = null;
        }
        if (active is not null && !active.ReceiptUncertain && nowUtc >= active.ExpiresAtUtc)
        {
            active.Expire(nowUtc);
            if (replaced?.TappedLoadId == active.Id)
            {
                var form = await outcomes.ViewFormNameAsync(active, ct);
                return await AnswerAsync(contact, row, row.RequestId,
                    [new(WhatsAppConversationalLoadReplyPolicy.Expired(active.LifetimeHours, active.Culture, form))], -1, ct);
            }
            active = null;
        }
        if (active is not null)
        {
            if (active.ReceiptUncertain && replaced?.Plan is { } uncertainPlan && active.Id == uncertainPlan.Payload.LoadId)
            {
                active.Resume();
                return await ProposeAsync(contact, row, active, uncertainPlan, null, null, ct);
            }
            if (!active.ReceiptUncertain && replaced?.Plan is { } currentPlan && active.Id == currentPlan.Payload.LoadId
                && active.Revision == currentPlan.Payload.Revision)
            {
                active.Resume();
                return await ProposeAsync(contact, row, active, currentPlan, null, null, ct);
            }
        }
        if (replaced?.TappedLoadId is { } endedId && endedId != active?.Id
            && await conversations.GetLoadAsync(contact.Id, endedId, ct) is { IsFinished: true } ended
            && ended.ActorUserId == actor && ended.LinkRevision == contact.LinkRevision)
        {
            var finishedText = await outcomes.FinishedTextAsync(ended, ct);
            return await AnswerAsync(contact, row, row.RequestId, [new(finishedText)], -1, ct);
        }
        return await AnswerAsync(contact, row, row.RequestId, [new(Text("LoadReplaced", active?.Culture ?? culture))], -1, ct);
    }

    public async Task<WhatsAppConversationalLoadTurnResult> AnswerUnavailableAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, string culture,
        CancellationToken ct) =>
        await AnswerAsync(contact, row, row.RequestId, [new(Text("LoadUnavailable", (await conversations.GetActiveLoadAsync(contact.Id, ct))?.Culture ?? culture))],
            -1, ct);

    /// <summary>
    /// B1 and CC-D10: what Formularios makes of a load with these values, read outside the unit of work: one that starts with the values
    /// of a proposal of the form, or one that moved to the version conversed now.
    /// </summary>
    public Task<StructuredConversationProposal?> ReadAsync(WhatsAppConversationalLoadRow load, IReadOnlyList<StructuredConversationChange> changes,
        CancellationToken ct) => readings.ProposeAsync(load, changes, ct);

    /// <summary>
    /// B1: starts the conversation's load with what Formularios made of the proposal of the form, and answers it as a turn: the first
    /// missing question, or the summary. The reference's first message is the offer of the day (CC-D7). Never over another load.
    /// </summary>
    public async Task<WhatsAppConversationalLoadTurnResult> StartAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, WhatsAppConversationalLoadStart start,
        CancellationToken ct)
    {
        if (contact.UserId is not { } actor || contact.WaId is null || !await CanCreateAsync(actor, ct))
            return WhatsAppConversationalLoadTurnResult.Stale;
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var existing = await conversations.GetActiveLoadAsync(contact.Id, ct);
        if (existing is not null && (existing.ActorUserId != actor || existing.LinkRevision != contact.LinkRevision))
        {
            existing.EndForLink(nowUtc);
            existing = null;
        }
        if (existing is not null && !existing.ReceiptUncertain && nowUtc >= existing.ExpiresAtUtc)
        {
            existing.Expire(nowUtc);
            existing = null;
        }
        if (existing is not null)
        {
            if (start.ExistingActive is not { } activePlan || activePlan.Payload.LoadId != existing.Id)
                return WhatsAppConversationalLoadTurnResult.Stale;
            existing.Resume();
            return await ProposeAsync(contact, row, existing, activePlan, null, null, ct);
        }
        var load = WhatsAppConversationalLoad.Start(contact.Id, start.DefinitionId, start.VersionId, actor, contact.LinkRevision, start.Culture,
            nowUtc, (await outcomes.FindSettingsAsync(ct)).FlowSessionLifetimeHours);
        var plan = new WhatsAppConversationalLoadTurnPlan(start.ProposalId, new(load.Id, load.Revision, WhatsAppConversationalLoadIntents.Change, []),
            start.Made, new Dictionary<Guid, string>(), new HashSet<Guid>(), start.Said) { Form = start.Made.Reading.Form };
        var answered = await ProposeAsync(contact, row, load, plan, Text("LoadStart", load.Culture, start.Made.Reading.Form), start.DefinitionId, ct);
        // Only a load whose answer goes starts: one that does not fit leaves nothing behind for the person who answers.
        if (answered == WhatsAppConversationalLoadTurnResult.Answered) conversations.Add(load);
        return answered;
    }

    /// <summary>
    /// CC-D10: after the load moved to the version conversed now, under the lock that moved it, asks what is new in it or shows the summary
    /// again, after saying that the form changed.
    /// </summary>
    public async Task<WhatsAppConversationalLoadTurnResult> AnswerMovedAsync(WhatsAppContact contact, WhatsAppAssistantRequest row,
        WhatsAppConversationalLoad load, Guid proposalId, StructuredConversationProposal made, CancellationToken ct, string timeZoneId = "UTC",
        IReadOnlyDictionary<Guid, WhatsAppConversationalLoadGoneFile>? described = null)
    {
        var filesDescribed = described ?? (load.Files.Count == 0
            ? new Dictionary<Guid, WhatsAppConversationalLoadGoneFile>()
            : await DescribeAsync(WhatsAppConversationalLoadRow.From(load), null, ct));
        var result = await ProposeAsync(contact, row, load, new WhatsAppConversationalLoadTurnPlan(proposalId,
            new(load.Id, load.Revision, WhatsAppConversationalLoadIntents.Change, []), made, new Dictionary<Guid, string>(), new HashSet<Guid>())
            { Form = made.Reading.Form, Described = filesDescribed, TimeZoneId = timeZoneId }, Text("LoadVersionMoved", load.Culture), null, ct);
        if (result == WhatsAppConversationalLoadTurnResult.Answered) load.ClearUnavailableReason();
        return result;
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
        if (!await CanCreateAsync(load.ActorUserId, ct))
            return await AnswerAsync(contact, row, plan.ProposalId, [new(Text("LoadUnavailable", load.Culture))], -1, ct);
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var culture = load.Culture;
        // CC-D8: its time ran out before the retention marked it; the notice goes when the person writes again, with the sealed time.
        if (!load.ReceiptUncertain && nowUtc >= load.ExpiresAtUtc)
        {
            load.Expire(nowUtc);
            return await AnswerAsync(contact, row, plan.ProposalId, [new(WhatsAppConversationalLoadReplyPolicy.Expired(load.LifetimeHours, culture, plan.Form))],
                -1, ct);
        }
        switch (plan.Payload.Intent)
        {
            case WhatsAppConversationalLoadIntents.Cancel:
                var cancelled = Cancelled(load, nowUtc, plan.Form);
                return await AnswerAsync(contact, row, plan.ProposalId, [new(cancelled)], -1, ct);
            case WhatsAppConversationalLoadIntents.CancelAndAsk:
                var told = Cancelled(load, nowUtc, plan.Form);
                // The note takes the message's next free place; what the general turn answers for it goes after (review of 2026-12-14).
                var taken = await requests.CountActionsAsync(contact.Id, row.SourceMessageId, ct);
                var note = WhatsAppAssistantRequest.CreateLoadMessage(row, Guid.CreateVersion7(), taken + 1, nowUtc, taken);
                requests.Add(note);
                if (await AnswerAsync(contact, note, plan.ProposalId, [new(told)], -1, ct) != WhatsAppConversationalLoadTurnResult.Answered)
                    return WhatsAppConversationalLoadTurnResult.Stale;
                // ADR 0039: the same message waits for the general turn; its contact's entry wakes up with this unit of work.
                outbox.Publish(new WhatsAppInboundPending(contact.Id));
                return WhatsAppConversationalLoadTurnResult.Reinterpret;
            case WhatsAppConversationalLoadIntents.HandOff:
                return WhatsAppConversationalLoadTurnResult.HandOff;
        }
        return await ProposeAsync(contact, row, load, plan, null, null, ct);
    }

    // What the owner made of the load, in another revision when it changed, and its answer: what is missing, one question at a time, or
    // the summary. An opening goes before it: the load that starts (B1) or the version it moved to (CC-D10).
    private async Task<WhatsAppConversationalLoadTurnResult> ProposeAsync(WhatsAppContact contact, WhatsAppAssistantRequest row,
        WhatsAppConversationalLoad load, WhatsAppConversationalLoadTurnPlan plan, string? opening, Guid? offer, CancellationToken ct)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var culture = load.Culture;
        var made = plan.Proposal ?? throw new InvalidOperationException("A load's proposal that reads the form came without what the owner made of it.");
        var before = load.Values;
        // E5: the files after what a file of the chat or a tap did, trimmed to the visible questions and their caps, and still retained.
        var questions = WhatsAppConversationalLoadFileStepPolicy.Questions(made);
        var step = load.ReceiptUncertain ? null : plan.FileStep;
        var files = load.ReceiptUncertain ? load.Files : NormalizeFiles(step?.Files ?? load.Files, questions);
        var gone = new List<WhatsAppConversationalLoadGoneFile>(plan.Gone);
        if (!load.ReceiptUncertain && files.Count > 0)
        {
            var cutoffUtc = nowUtc.AddDays(-(await outcomes.FindSettingsAsync(ct)).MessageRetentionDays);
            var keptIds = await readings.ListRetainedAsync(contact.Id, [.. files.Select(file => file.MessageId)], cutoffUtc, ct);
            if (keptIds.Count < files.Count)
            {
                foreach (var expired in files.Where(file => !keptIds.Contains(file.MessageId)))
                    if (gone.All(item => item.MessageId != expired.MessageId))
                        gone.Add(plan.Described.TryGetValue(expired.MessageId, out var info)
                            ? info
                            : new(expired.MessageId, expired.Type == WhatsAppConversationalLoadFilePolicy.PhotoType, "", DateTime.UnixEpoch));
                files = Reindex(files.Where(file => keptIds.Contains(file.MessageId)));
            }
        }
        // What the owner made of it: the values proposed or, for any intent, what the server completes (the option it starts with, what a
        // condition hides) or clearing a pending question about a file. Never over a receipt the owner may have saved.
        var changed = !load.ReceiptUncertain
            && (!Same(before, made.Answers) || !files.SequenceEqual(load.Files) || load.Pending is not null || step?.Pending is not null);
        var missing = Missing(made, files);
        // «Confirmar» only when nothing required is missing, files included: what is missing is asked first.
        var summary = step?.Question is null && (missing.Count == 0 || load.ReceiptUncertain);
        var form = made.Reading.Form;
        var lead = plan.Payload.Intent switch
        {
            WhatsAppConversationalLoadIntents.Unsure => Text(summary ? "LoadAskCancel" : "LoadAskCancelMissing", culture, form),
            WhatsAppConversationalLoadIntents.OtherForm => Text(summary ? "LoadOtherForm" : "LoadOtherFormMissing", culture, form),
            // The summary as it was sealed: «Confirmar» repeats that receipt and the owner answers what it saved.
            _ when load.ReceiptUncertain => Text("LoadReceiptUncertain", culture),
            _ => NotTaken(made, culture),
        };
        if (step?.Lead is { } filed) lead = lead is null ? filed : filed + "\n\n" + lead;
        if (!load.ReceiptUncertain && gone.Count > 0)
        {
            var goneLead = WhatsAppConversationalLoadReplyPolicy.FilesGone(gone, culture, plan.TimeZoneId);
            lead = lead is null ? goneLead : goneLead + "\n\n" + lead;
        }
        if (opening is not null) lead = lead is null ? opening : opening + "\n\n" + lead;
        var reviewIds = load.ReceiptUncertain ? load.ReviewFieldIds : NextReviewFieldIds(load, made, before, plan, changed);
        var defaultIds = NextDefaultFieldIds(made);
        var answerFieldId = step?.Question is not null ? Guid.Empty : !summary && missing.Count > 0 ? missing[0].FieldId : (Guid?)null;
        var messages = step?.Question is { } question
            ? lead is null ? question : [new(lead), .. question]
            : summary
            ? WhatsAppConversationalLoadTextPolicy.Summary(form, lead, Lines(made, before, plan, changed, load.Files, files, reviewIds, culture), culture)
            : WhatsAppConversationalLoadTextPolicy.Missing(lead, [.. missing.Select(line => line.Label)], Ask(missing[0], made), culture);
        // Checked before the load changes: an answer that does not fit its six messages leaves the load as it was, for a person.
        if (messages.Count > WhatsAppAssistantRequest.MaxLoadMessages) return WhatsAppConversationalLoadTurnResult.TooLong;
        if (changed)
            Expect(load.Propose(made.Answers, files, nowUtc, (await outcomes.FindSettingsAsync(ct)).FlowSessionLifetimeHours, step?.Pending));
        // «sí, guardalo»: the summary again; a refused receipt is shown again as another revision (rule 6), any other keeps its own.
        else if (load.ReceiptSpent) Expect(load.Reissue(nowUtc, (await outcomes.FindSettingsAsync(ct)).FlowSessionLifetimeHours));
        if (!load.ReceiptUncertain) load.MarkToReview(reviewIds, defaultIds);
        return await AnswerAsync(contact, row, plan.ProposalId, messages, summary ? messages.Count - 1 : -1, ct, load,
            carriesValues: summary || lead is not null || step?.Pending?.Kind == WhatsAppConversationalLoadPendingKind.Use, offer, answerFieldId);
    }

    private async Task<WhatsAppConversationalLoadTurnResult> AnswerAsync(WhatsAppContact contact, WhatsAppAssistantRequest first, Guid proposalId,
        IReadOnlyList<WhatsAppConversationalLoadMessage> messages, int summaryButtons, CancellationToken ct, WhatsAppConversationalLoad? load = null,
        bool carriesValues = false, Guid? offer = null, Guid? answerFieldId = null)
    {
        // After the note of a load cancelled with words, what the same message answers goes after it (CC-D6).
        var taken = messages.Count > 1 ? await requests.CountActionsAsync(contact.Id, first.SourceMessageId, ct) : 0;
        return Queue(contact, first, proposalId, messages, summaryButtons, taken, load, carriesValues, offer, answerFieldId)
            ? WhatsAppConversationalLoadTurnResult.Answered : WhatsAppConversationalLoadTurnResult.Stale;
    }

    // What the person still has to answer: the visible required questions without a value, not computed, and a question of files without
    // one of the load's.
    // E5: a question of files with fewer than its minimum is missing too, whether required or not, once it has any.
    private static List<StructuredConversationLine> Missing(StructuredConversationProposal made, IReadOnlyList<WhatsAppConversationalLoadFile> files)
    {
        var minimum = WhatsAppConversationalLoadFileStepPolicy.Questions(made).ToDictionary(question => question.FieldId, question => question.MinFiles);
        return [.. made.Lines.Where(line => FileTypes.Contains(line.Type)
            ? files.Count(file => file.FieldId == line.FieldId) < Math.Max(line.Required ? 1 : 0, minimum.GetValueOrDefault(line.FieldId, 0))
            : line.Required && !line.IsComputed && line.Display is null)];
    }

    private static WhatsAppConversationalLoadAsk Ask(StructuredConversationLine line, StructuredConversationProposal? made = null) => line.Type switch
    {
        _ when FileTypes.Contains(line.Type) => new(line.Label, WhatsAppConversationalLoadAskKind.File, MinFiles: made is null ? 0
            : WhatsAppConversationalLoadFileStepPolicy.Questions(made).FirstOrDefault(question => question.FieldId == line.FieldId)?.MinFiles ?? 0),
        "boolean" => new(line.Label, WhatsAppConversationalLoadAskKind.YesNo),
        "choice" => new(line.Label, WhatsAppConversationalLoadAskKind.Options, line.Options?.Select(option => option.Title).ToArray()),
        _ => new(line.Label, WhatsAppConversationalLoadAskKind.Text),
    };

    private static List<WhatsAppConversationalLoadLine> Lines(StructuredConversationProposal made, IReadOnlyDictionary<string, string> before,
        WhatsAppConversationalLoadTurnPlan plan, bool changed, IReadOnlyList<WhatsAppConversationalLoadFile> filesBefore,
        IReadOnlyList<WhatsAppConversationalLoadFile> files, IReadOnlyCollection<Guid> reviewFieldIds, string culture)
    {
        var reviewSet = reviewFieldIds.ToHashSet();
        return [.. made.Lines.Select(line =>
        {
            if (FileTypes.Contains(line.Type))
            {
                var (display, count, moved) = WhatsAppConversationalLoadFileStepPolicy.Line(line.FieldId, filesBefore, files, plan.Described, culture, plan.TimeZoneId);
                return new WhatsAppConversationalLoadLine(line.Label, display, line.Section,
                    Changed: moved && filesBefore.Any(file => file.FieldId == line.FieldId), Files: count);
            }
            var taken = Taken(line, made, before, changed);
            var review = reviewSet.Contains(line.FieldId);
            // The words go only as the person wrote them in the turn that took the value.
            return new WhatsAppConversationalLoadLine(line.Label, line.Display, line.Section, line.IsDefault,
                taken && before.ContainsKey(line.Key), review,
                review && taken && plan.Said.Contains(line.FieldId) ? plan.Heard[line.FieldId] : null);
        })];
    }

    private static bool Taken(StructuredConversationLine line, StructuredConversationProposal made, IReadOnlyDictionary<string, string> before,
        bool changed) => changed && made.Answers.GetValueOrDefault(line.Key) != before.GetValueOrDefault(line.Key);

    private static Guid[] NextDefaultFieldIds(StructuredConversationProposal made) =>
        [.. made.Lines.Where(line => line.IsDefault).Select(line => line.FieldId)];

    // Deduced (CC-D4): a value taken that is not an untouched initial default and is not, by whole words or numbers, in what the person
    // wrote; persists across revisions until the person writes it literally or changes it.
    private static Guid[] NextReviewFieldIds(WhatsAppConversationalLoad load, StructuredConversationProposal made,
        IReadOnlyDictionary<string, string> before, WhatsAppConversationalLoadTurnPlan plan, bool changed)
    {
        var previous = load.ReviewFieldIds.ToHashSet();
        var result = new List<Guid>();
        foreach (var line in made.Lines)
        {
            if (line.Display is null || line.IsDefault || line.IsComputed || FileTypes.Contains(line.Type)) continue;
            if (Taken(line, made, before, changed))
            {
                if (!SaidContainsValue(plan.Written, line.Display)) result.Add(line.FieldId);
            }
            else if (previous.Contains(line.FieldId) && !SaidContainsValue(plan.Written, line.Display))
            {
                result.Add(line.FieldId);
            }
        }
        return [.. result];
    }

    private static string Normalize(string text) => text.Trim().TrimEnd('.', '!');

    private static IReadOnlyList<WhatsAppConversationalLoadFile> Reindex(IEnumerable<WhatsAppConversationalLoadFile> files)
    {
        var list = files.ToArray();
        if (list.Length == 0) return [];
        var positions = list.GroupBy(file => file.FieldId)
            .SelectMany(group => group.OrderBy(file => file.Position).Select((file, position) => (file.MessageId, position)))
            .ToDictionary(pair => pair.MessageId, pair => pair.position);
        return [.. list.Select(file => file with { Position = positions[file.MessageId] })];
    }

    private static IReadOnlyList<WhatsAppConversationalLoadFile> NormalizeFiles(IReadOnlyList<WhatsAppConversationalLoadFile> files,
        IReadOnlyList<WhatsAppConversationalLoadFileQuestion> questions)
    {
        if (files.Count == 0) return files;
        var byField = questions.ToDictionary(question => question.FieldId);
        var allowed = files.Where(file => byField.ContainsKey(file.FieldId))
            .GroupBy(file => file.FieldId)
            .SelectMany(group =>
            {
                var question = byField[group.Key];
                return group.OrderBy(file => file.Position).Take(question.MaxFiles)
                    .Select((file, position) => new WhatsAppConversationalLoadFile(file.FieldId, position, file.MessageId, question.Type));
            })
            .ToDictionary(file => file.MessageId);
        var kept = files.Where(file => allowed.ContainsKey(file.MessageId)).Select(file => allowed[file.MessageId]).ToArray();
        return kept.SequenceEqual(files) ? files : kept;
    }

    private static bool SaidContainsValue(string? said, string shown)
    {
        if (string.IsNullOrWhiteSpace(said)) return false;
        var foldedSaid = Fold(said);
        var foldedShown = Fold(Normalize(shown));
        if (foldedShown.Length == 0) return false;
        if (ContainsWholePhrase(foldedSaid, foldedShown)) return true;
        var plainDigits = PlainNumber(foldedShown);
        return plainDigits is not null && ContainsWholePhrase(foldedSaid, plainDigits);
    }

    private static bool ContainsWholePhrase(string text, string phrase)
    {
        var start = 0;
        while ((start = text.IndexOf(phrase, start, StringComparison.Ordinal)) >= 0)
        {
            var end = start + phrase.Length;
            var wordBefore = char.IsLetterOrDigit(phrase[0]) && start > 0 && char.IsLetterOrDigit(text[start - 1]);
            var wordAfter = char.IsLetterOrDigit(phrase[^1]) && end < text.Length && char.IsLetterOrDigit(text[end]);
            var numBefore = char.IsDigit(phrase[0]) && start > 0
                && (text[start - 1] == '-' || text[start - 1] is ':' or '/' or '.' or ',' && start >= 2 && char.IsDigit(text[start - 2]));
            var numAfter = char.IsDigit(phrase[^1]) && end < text.Length
                && text[end] is ':' or '/' or '.' or ',' or '-' && end + 1 < text.Length && char.IsDigit(text[end + 1]);
            if (!wordBefore && !wordAfter && !numBefore && !numAfter && !(phrase == "no" && FollowedBySe(text, end))) return true;
            start++;
        }
        return false;
    }

    // «No sé» in the message is not the person answering «No» to a yes/no question of the file.
    private static bool FollowedBySe(string text, int index)
    {
        var cursor = index;
        while (cursor < text.Length && text[cursor] is ' ' or '\t') cursor++;
        return cursor + 2 <= text.Length && text[cursor] == 's' && text[cursor + 1] == 'e'
            && (cursor + 2 == text.Length || !char.IsLetterOrDigit(text[cursor + 2]));
    }

    private static string? PlainNumber(string foldedShown)
    {
        var trimmed = foldedShown.TrimStart('$', ' ').Trim();
        if (trimmed.Length == 0 || !trimmed.All(ch => char.IsDigit(ch) || ch is '.' or ',')) return null;
        if (trimmed.EndsWith(",00", StringComparison.Ordinal) || trimmed.EndsWith(".00", StringComparison.Ordinal))
            trimmed = trimmed[..^3];
        var digits = string.Concat(trimmed.Where(char.IsDigit));
        return digits.Length > 0 && digits != foldedShown ? digits : null;
    }

    private static string Fold(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(ch));
        return builder.ToString();
    }

    // What was not taken, one line per question, with the owner's reason in the person's language.
    private static string? NotTaken(StructuredConversationProposal made, string culture)
    {
        var lines = made.Problems.Select(problem => made.Lines.FirstOrDefault(line => line.FieldId == problem.FieldId) is { } line
                && ErrorMessages.ResourceManager.GetString(problem.Code, CultureInfo.GetCultureInfo(culture)) is { Length: > 0 } reason
            ? Text("LoadNotTaken", culture, line.Label, reason) : null).OfType<string>().Distinct().ToArray();
        return lines.Length == 0 ? null : string.Join('\n', lines);
    }

    // Each message is a reference of its own after the first, as the actions of a reply, in order by milliseconds (H6). The summary's
    // buttons carry the load and its revision; the options of a question read as their titles. The first message of a load that starts
    // names its form: it is the offer of the day (B1, CC-D7).
    private bool Queue(WhatsAppContact contact, WhatsAppAssistantRequest first, Guid proposalId, IReadOnlyList<WhatsAppConversationalLoadMessage> messages,
        int summaryButtons, int taken, WhatsAppConversationalLoad? load = null, bool carriesValues = false, Guid? offer = null,
        Guid? answerFieldId = null)
    {
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        if (messages.Count is 0 or > WhatsAppAssistantRequest.MaxLoadMessages || contact.WaId is not { } waId) return false;
        for (var index = 0; index < messages.Count; index++)
        {
            var message = messages[index];
            var row = first;
            if (index > 0)
            {
                row = WhatsAppAssistantRequest.CreateLoadMessage(first, Guid.CreateVersion7(), taken + index, nowUtc, taken);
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
                    : load is not null
                    ? WhatsAppConversationalLoadReplyCodec.EncodeAnswer(load.Id, load.Revision, answerFieldId ?? Guid.Empty, place)
                    : WhatsAppConversationalLoadReplyCodec.AnswerPrefix + Guid.Empty.ToString("N") + ":0:"
                        + WhatsAppConversationalLoadReplyCodec.FieldHash(answerFieldId ?? Guid.Empty) + ":"
                        + place.ToString(CultureInfo.InvariantCulture), title, 0)).ToArray();
            var outgoingRequestId = index == 0 && row.QuestionOutgoingId.HasValue ? Guid.CreateVersion7() : row.RequestId;
            var outgoing = message switch
            {
                { Rows: { } rows, ListButton: { } button } => WhatsAppOutgoingMessage.CreateAssistantList(row.SubjectUserId, contact.Id, outgoingRequestId,
                    message.Body, button, Ids(rows)!, requestedAtUtc, contact.LinkRevision, waId, row.ModeRevision),
                { Buttons: { } buttons } => WhatsAppOutgoingMessage.CreateAssistantQuickReplies(row.SubjectUserId, contact.Id, outgoingRequestId,
                    message.Body, Ids(buttons)!, requestedAtUtc, contact.LinkRevision, waId, row.ModeRevision),
                _ => WhatsAppOutgoingMessage.CreateAssistantText(row.SubjectUserId, contact.Id, outgoingRequestId, message.Body, requestedAtUtc,
                    contact.LinkRevision, waId, row.ModeRevision),
            };
            var fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(row.RequestId.ToString("N") + proposalId.ToString("N"))));
            if (!row.Ready(proposalId, index == 0 ? offer : null, nowUtc) || !row.Accept(outgoing.Id, fingerprint, null, nowUtc))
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

    // Cancelled with words, naming the form. A confirmation that gave up may have been saved, so the text does not say that nothing was.
    private static string Cancelled(WhatsAppConversationalLoad load, DateTime nowUtc, string? form)
    {
        var uncertain = load.ReceiptUncertain;
        Expect(load.Cancel(null, nowUtc));
        return uncertain ? Text("LoadCancelledUncertain", load.Culture) : WhatsAppConversationalLoadReplyPolicy.Cancelled(form, load.Culture);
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
