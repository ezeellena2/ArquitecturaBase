using System.Text.Json;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.WhatsApp;

/// <summary>In course, paused by Atención manual (CC-D9), confirming a receipt, or ended: confirmed, cancelled or expired.</summary>
public enum WhatsAppConversationalLoadState { InProgress, Paused, Confirming, Confirmed, Cancelled, Expired }

/// <summary>
/// A file of the load: the copy of a message of the chat (its id), for a question of the form, its place there and the question's type,
/// as the capture compares it.
/// </summary>
public sealed record WhatsAppConversationalLoadFile(Guid FieldId, int Position, Guid MessageId, string Type);

/// <summary>
/// A file of the load as its capture sends it, sealed when the receipt is taken: the copy's key, name, type and SHA-256 enter the
/// owner's fingerprint, so a retry after the retention emptied the message is still the same capture.
/// </summary>
public sealed record WhatsAppConversationalLoadSealedFile(Guid FieldId, int Position, Guid MessageId, string Type, string SourceId, string Name,
    string ContentType, string Sha256)
{
    public WhatsAppConversationalLoadFile File => new(FieldId, Position, MessageId, Type);
}

/// <summary>
/// AB-338, E5: what a revision asks about a file of the chat. Which question it goes to (<see cref="Question"/>, the questions as
/// choices), which file to take out (<see cref="Remove"/>, the files), whether to replace the one of a question that takes one
/// (<see cref="Replace"/>), whether to use what the file was read to say (<see cref="Use"/>, the values by question), or which to take
/// out to make room for it in a full question (<see cref="Room"/>).
/// </summary>
public enum WhatsAppConversationalLoadPendingKind { Question, Remove, Replace, Use, Room }

/// <summary>
/// AB-338, E5: what the current revision asked about a file: the message of the file it is about, the choices it gave (questions or
/// files) and, to use what a file was read to say, its values by question, content of the chat as the load's own.
/// </summary>
public sealed record WhatsAppConversationalLoadPending(WhatsAppConversationalLoadPendingKind Kind, Guid? MessageId, IReadOnlyList<Guid> Choices,
    IReadOnlyDictionary<Guid, string>? Values = null)
{
    public override string ToString() => "WhatsAppConversationalLoadPending { Values = [REDACTED] }";
}

/// <summary>
/// AB-338, rule 2: the load in course of a conversation, its source of truth (not the history). It keeps the version, the values
/// proposed by question (by the key the capture takes), the files of the chat and a revision with its receipt: every change is
/// another revision, another receipt and the expiry sealed with the setting of that moment (CC-D8). Confirming takes the receipt of
/// the tapped revision (rule 4); confirming, cancelling or expiring empties the values, and the row stays, like a Flow's session, so
/// the origin of the response can be read. The ids of the form are opaque.
/// </summary>
public sealed class WhatsAppConversationalLoad : Entity
{
    public const int MaxFiles = 10;
    public const int MaxValues = 200;
    public const int MaxValuesJsonLength = 1024 * 1024;
    public const int MaxReasonCodeLength = 128;
    public const int MaxFileTypeLength = 32;

    private WhatsAppConversationalLoad(Guid id) : base(id) { }

    public Guid ContactId { get; private set; }
    public Guid DefinitionId { get; private set; }
    public Guid VersionId { get; private set; }

    /// <summary>The person's account and the revision of the link when the load started: another link never inherits it.</summary>
    public Guid ActorUserId { get; private set; }
    public long LinkRevision { get; private set; }

    /// <summary>The person's language when the load started (es or en): its fixed texts and the capture's presentation.</summary>
    public string Culture { get; private set; } = "es";
    public WhatsAppConversationalLoadState State { get; private set; }
    public long Revision { get; private set; }

    /// <summary>The receipt of the current revision: the capture is idempotent by it (rule 6).</summary>
    public Guid ReceiptId { get; private set; }

    /// <summary>When the current revision sealed its receipt: what the capture says was submitted, the same on every retry.</summary>
    public DateTime ReceiptIssuedAtUtc { get; private set; }
    public string? ValuesJson { get; private set; }
    public string? FilesJson { get; private set; }

    /// <summary>The questions the latest summary asked to check («revisá», CC-D4), which «Ver la carga» says too: their ids, no value.</summary>
    public string? ReviewJson { get; private set; }

    /// <summary>E5: what the current revision asked about a file, read back by a tap on its options; the next revision forgets it.</summary>
    public string? PendingJson { get; private set; }

    /// <summary>The setting sealed with the last change, which the notice of the expiry names.</summary>
    public int LifetimeHours { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    /// <summary>The tap on «Confirmar» that took the receipt, and its id at Meta: completing the confirmation answers it and marks it.</summary>
    public Guid? ConfirmingTapId { get; private set; }
    public string? ConfirmingTapWaMessageId { get; private set; }

    /// <summary>
    /// The files as the capture of the receipt sends them, sealed with it. They stay after the confirmation gave up, because the owner
    /// may have saved that receipt (<see cref="ReceiptUncertain"/>).
    /// </summary>
    public string? ConfirmingFilesJson { get; private set; }

    /// <summary>The receipt of the revision was refused: its summary is an old one, and showing it again is another revision (rule 6).</summary>
    public bool ReceiptSpent { get; private set; }

    /// <summary>The failures of the confirmation in course, counted like the acquisition of a file (<see cref="WhatsAppAcquisitionRetry"/>).</summary>
    public int ConfirmFailureCount { get; private set; }
    public DateTime? ConfirmFirstFailureAtUtc { get; private set; }
    public Guid? RecordId { get; private set; }
    public long? RecordNumber { get; private set; }

    /// <summary>Why the load went back in course or ended: the code the owner gave, or one of the load's, with its question and item.</summary>
    public string? ReasonCode { get; private set; }
    public Guid? ReasonFieldId { get; private set; }
    public int? ReasonRow { get; private set; }

    /// <summary>Who discarded it from Atención manual; null when the person cancelled it.</summary>
    public Guid? CancelledByUserId { get; private set; }
    public DateTime? FinishedAtUtc { get; private set; }

    /// <summary>The messages its turns interpreted, against its own cap (CC-D7), apart from the replies of the day.</summary>
    public int InterpretedCount { get; private set; }

    public IReadOnlyDictionary<string, string> Values => ValuesJson is null
        ? new Dictionary<string, string>(StringComparer.Ordinal)
        : JsonSerializer.Deserialize<Dictionary<string, string>>(ValuesJson)!;

    public IReadOnlyList<WhatsAppConversationalLoadFile> Files => FilesJson is null
        ? [] : JsonSerializer.Deserialize<WhatsAppConversationalLoadFile[]>(FilesJson)!;

    public WhatsAppConversationalLoadPending? Pending => PendingJson is null
        ? null : JsonSerializer.Deserialize<WhatsAppConversationalLoadPending>(PendingJson);

    public IReadOnlyList<Guid> ReviewFieldIds => ReadReviewState(ReviewJson).Review;

    public IReadOnlyList<Guid> DefaultFieldIds => ReadReviewState(ReviewJson).Defaults;

    public IReadOnlyList<WhatsAppConversationalLoadSealedFile> ConfirmingFiles => ConfirmingFilesJson is null
        ? [] : JsonSerializer.Deserialize<WhatsAppConversationalLoadSealedFile[]>(ConfirmingFilesJson)!;

    /// <summary>Confirmed, cancelled or expired.</summary>
    public bool IsFinished => !IsActive;

    /// <summary>
    /// The confirmation of this receipt gave up without knowing whether the owner saved it. For E4: no other revision replaces it
    /// (<see cref="Propose"/>, <see cref="Reissue"/> and <see cref="RemoveFiles"/> refuse it with
    /// <see cref="WhatsAppConversationalLoadErrors.ReceiptInUse"/>); the next «Confirmar» of its summary repeats it as it was sealed, and
    /// the owner answers the number it saved or captures it, also after the load's time: the confirmation was taken in time. Like one
    /// being confirmed, it does not expire; it can be cancelled or discarded.
    /// </summary>
    public bool ReceiptUncertain => State != WhatsAppConversationalLoadState.Confirming && ConfirmingFilesJson is not null;

    /// <summary>In course, paused or being confirmed: the one load of its conversation.</summary>
    public bool IsActive => State is WhatsAppConversationalLoadState.InProgress or WhatsAppConversationalLoadState.Paused
        or WhatsAppConversationalLoadState.Confirming;

    public static WhatsAppConversationalLoad Start(Guid contactId, Guid definitionId, Guid versionId, Guid actorUserId, long linkRevision,
        string culture, DateTime nowUtc, int lifetimeHours)
    {
        if (culture is not ("es" or "en")) throw new ArgumentOutOfRangeException(nameof(culture), "The load speaks es or en.");
        ArgumentOutOfRangeException.ThrowIfEqual(contactId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(definitionId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(versionId, Guid.Empty);
        ArgumentOutOfRangeException.ThrowIfEqual(actorUserId, Guid.Empty);
        var load = new WhatsAppConversationalLoad(Guid.CreateVersion7())
        {
            ContactId = contactId, DefinitionId = definitionId, VersionId = versionId, ActorUserId = actorUserId,
            LinkRevision = linkRevision, Culture = culture, State = WhatsAppConversationalLoadState.InProgress, CreatedAtUtc = nowUtc,
            ValuesJson = Serialize(new Dictionary<string, string>(StringComparer.Ordinal)), FilesJson = Serialize(Array.Empty<WhatsAppConversationalLoadFile>()),
        };
        load.NextRevision(nowUtc, lifetimeHours);
        return load;
    }

    /// <summary>
    /// The values and files of a new summary: another revision, with its receipt and the expiry of the setting of now, and what it asks
    /// about a file (E5), if anything. Never over a receipt the owner may have saved (<see cref="ReceiptUncertain"/>).
    /// </summary>
    public Result Propose(IReadOnlyDictionary<string, string> values, IReadOnlyList<WhatsAppConversationalLoadFile> files, DateTime nowUtc, int lifetimeHours,
        WhatsAppConversationalLoadPending? pending = null)
    {
        if (State != WhatsAppConversationalLoadState.InProgress) return WhatsAppConversationalLoadErrors.NotInProgress;
        if (ReceiptUncertain) return WhatsAppConversationalLoadErrors.ReceiptInUse;
        if (nowUtc >= ExpiresAtUtc) return WhatsAppConversationalLoadErrors.Expired;
        if (!AreValid(values, files) || pending is not null && !IsValid(pending)) return WhatsAppConversationalLoadErrors.InvalidValues;
        var json = Serialize(values);
        if (json.Length > MaxValuesJsonLength) return WhatsAppConversationalLoadErrors.InvalidValues;
        ValuesJson = json;
        FilesJson = Serialize(files);
        // Other values: what was to be checked is said again by their summary.
        ReviewJson = null;
        ClearReason();
        NextRevision(nowUtc, lifetimeHours);
        PendingJson = pending is null ? null : Serialize(pending);
        return Result.Success();
    }

    /// <summary>After <see cref="Propose"/>, the questions its summary marks «revisá» and those still holding an untouched default option.</summary>
    public void MarkToReview(IReadOnlyCollection<Guid> fieldIds, IReadOnlyCollection<Guid>? defaultFieldIds = null)
    {
        if (State != WhatsAppConversationalLoadState.InProgress) return;
        var review = fieldIds.Where(id => id != Guid.Empty).Distinct().ToArray();
        var defaults = (defaultFieldIds ?? DefaultFieldIds).Where(id => id != Guid.Empty).Distinct().ToArray();
        ReviewJson = review.Length == 0 && defaults.Length == 0 ? null
            : defaults.Length == 0 ? Serialize(review)
            : Serialize(new StoredReviewState(review, defaults));
    }

    /// <summary>CC-D10: clears the temporary move reason once the moved version's proposal is presented without further value changes.</summary>
    public void ClearUnavailableReason()
    {
        if (!ReceiptUncertain && ReasonCode == "Forms.Record.ConversationUnavailable") ClearReason();
    }

    /// <summary>
    /// Step 1 of confirming: «Confirmar» of the latest summary, tapped before its time ran out, takes the receipt of its revision and seals
    /// the files as their capture sends them. A revision whose receipt was refused is an old summary; one whose confirmation gave up is
    /// confirmed again with the files it sealed.
    /// </summary>
    public Result BeginConfirm(long revision, Guid tapId, string tapWaMessageId, IReadOnlyList<WhatsAppConversationalLoadSealedFile> files,
        DateTime tappedAtUtc, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(tapId, Guid.Empty);
        ArgumentException.ThrowIfNullOrWhiteSpace(tapWaMessageId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tapWaMessageId.Length, WhatsAppMessage.MaxWaMessageIdLength);
        if (State != WhatsAppConversationalLoadState.InProgress) return WhatsAppConversationalLoadErrors.NotInProgress;
        if (revision != Revision || ReceiptSpent) return WhatsAppConversationalLoadErrors.StaleSummary;
        if (tappedAtUtc >= ExpiresAtUtc && !ReceiptUncertain) return WhatsAppConversationalLoadErrors.Expired;
        if (!files.Select(file => file.File).OrderBy(Order).SequenceEqual(Files.OrderBy(Order))
            || files.Any(file => string.IsNullOrWhiteSpace(file.SourceId) || string.IsNullOrWhiteSpace(file.Name)
                || string.IsNullOrWhiteSpace(file.ContentType) || file.Sha256.Length != 64)
            || ReceiptUncertain && !files.SequenceEqual(ConfirmingFiles))
            return WhatsAppConversationalLoadErrors.InvalidValues;
        State = WhatsAppConversationalLoadState.Confirming;
        ConfirmingTapId = tapId;
        ConfirmingTapWaMessageId = tapWaMessageId;
        ConfirmingFilesJson = Serialize(files);
        UpdatedAtUtc = nowUtc;
        return Result.Success();
    }

    /// <summary>
    /// The same values in another revision with another receipt: the summary shown again after its receipt was refused, when it is known
    /// that nothing was saved. A summary still current keeps its receipt (<see cref="WhatsAppConversationalLoadErrors.ReceiptInUse"/>),
    /// also one the owner may have saved.
    /// </summary>
    public Result Reissue(DateTime nowUtc, int lifetimeHours)
    {
        if (State != WhatsAppConversationalLoadState.InProgress) return WhatsAppConversationalLoadErrors.NotInProgress;
        if (!ReceiptSpent) return WhatsAppConversationalLoadErrors.ReceiptInUse;
        if (nowUtc >= ExpiresAtUtc) return WhatsAppConversationalLoadErrors.Expired;
        NextRevision(nowUtc, lifetimeHours);
        return Result.Success();
    }

    /// <summary>
    /// A confirmation that failed (the owner or the database did not answer): counted, and true once it gives up, with five failures
    /// and fifteen minutes since the first, the window in which a file that keeps failing stops holding the chat back
    /// (<see cref="WhatsAppAcquisitionRetry.StopsHolding"/>). Giving up risks nothing: the receipt stays for the next «Confirmar».
    /// </summary>
    public Result<bool> RegisterConfirmFailure(Guid receiptId, DateTime nowUtc)
    {
        if (Confirming(receiptId) is { } error) return error;
        ConfirmFailureCount = WhatsAppAcquisitionRetry.Count(ConfirmFailureCount);
        ConfirmFirstFailureAtUtc ??= nowUtc;
        UpdatedAtUtc = nowUtc;
        return WhatsAppAcquisitionRetry.StopsHolding(ConfirmFailureCount, ConfirmFirstFailureAtUtc, nowUtc);
    }

    /// <summary>
    /// The confirmation gave up: the load pauses with its values for a person, who can discard it. It is not known whether the owner
    /// saved the receipt, so it is not spent: the same revision, its receipt and its sealed files stay (<see cref="ReceiptUncertain"/>).
    /// </summary>
    public Result GiveUpConfirming(Guid receiptId, DateTime nowUtc)
    {
        if (Confirming(receiptId) is { } error) return error;
        SetReason(WhatsAppConversationalLoadErrors.ConfirmFailed.Code, null, null);
        var sealedFiles = ConfirmingFilesJson;
        LeaveConfirming(WhatsAppConversationalLoadState.Paused, nowUtc);
        ConfirmingFilesJson = sealedFiles;
        return Result.Success();
    }

    /// <summary>Step 3: the owner saved the receipt; the response keeps its number and the values go.</summary>
    public Result Confirm(Guid receiptId, Guid recordId, long number, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(recordId, Guid.Empty);
        if (Confirming(receiptId) is { } error) return error;
        RecordId = recordId;
        RecordNumber = number;
        ClearReason();
        Finish(WhatsAppConversationalLoadState.Confirmed, nowUtc);
        return Result.Success();
    }

    /// <summary>
    /// Step 3: the owner refused it. The load goes back in course with the reason and its revision is spent: «Confirmar» of that summary
    /// is an old one, and the next summary is another revision with another receipt (<see cref="Reissue"/>).
    /// </summary>
    public Result Reject(Guid receiptId, string reasonCode, Guid? fieldId, int? row, DateTime nowUtc)
    {
        if (Confirming(receiptId) is { } error) return error;
        SetReason(reasonCode, fieldId, row);
        LeaveConfirming(WhatsAppConversationalLoadState.InProgress, nowUtc);
        ReceiptSpent = true;
        return Result.Success();
    }

    /// <summary>
    /// Step 3: the owner could not take it now and kept nothing. The load goes back in course with the reason, and the same summary can
    /// be confirmed again with the same receipt.
    /// </summary>
    public Result ReturnUnsaved(Guid receiptId, string reasonCode, DateTime nowUtc)
    {
        if (Confirming(receiptId) is { } error) return error;
        SetReason(reasonCode, null, null);
        LeaveConfirming(WhatsAppConversationalLoadState.InProgress, nowUtc);
        return Result.Success();
    }

    /// <summary>
    /// CC-D10: the form is conversed in another version. The load goes to it with the answers of the questions that follow, in another
    /// revision; asking what is new is the conversation's.
    /// </summary>
    public Result MoveToVersion(Guid receiptId, Guid versionId, IReadOnlyDictionary<string, string> keptValues,
        IReadOnlyDictionary<Guid, string> keptFileTypes, string reasonCode, DateTime nowUtc, int lifetimeHours)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(versionId, Guid.Empty);
        if (Confirming(receiptId) is { } error) return error;
        // A file follows while its question still takes files, with the type it has in that version.
        var files = Files.Where(file => keptFileTypes.ContainsKey(file.FieldId)).Select(file => file with { Type = keptFileTypes[file.FieldId] }).ToArray();
        if (!AreValid(keptValues, files)) return WhatsAppConversationalLoadErrors.InvalidValues;
        VersionId = versionId;
        ValuesJson = Serialize(keptValues);
        FilesJson = Serialize(files);
        ReviewJson = null;
        SetReason(reasonCode, null, null);
        LeaveConfirming(WhatsAppConversationalLoadState.InProgress, nowUtc);
        NextRevision(nowUtc, lifetimeHours);
        return Result.Success();
    }

    /// <summary>Rule 5: the form is no longer conversed in any version, so nothing is saved and the values go.</summary>
    public Result EndUnavailable(Guid receiptId, string reasonCode, DateTime nowUtc)
    {
        if (Confirming(receiptId) is { } error) return error;
        SetReason(reasonCode, null, null);
        Finish(WhatsAppConversationalLoadState.Cancelled, nowUtc);
        return Result.Success();
    }

    /// <summary>
    /// Rule 2: the retention removed the copy of these files. They leave the load in another revision, so the summary that showed them
    /// is an old one; a question that needed them is missing again.
    /// </summary>
    public Result RemoveFiles(IReadOnlyCollection<Guid> messageIds, DateTime nowUtc, int lifetimeHours)
    {
        if (State != WhatsAppConversationalLoadState.InProgress) return WhatsAppConversationalLoadErrors.NotInProgress;
        if (ReceiptUncertain) return WhatsAppConversationalLoadErrors.ReceiptInUse;
        var current = Files;
        var kept = current.Where(file => !messageIds.Contains(file.MessageId)).ToArray();
        if (kept.Length == current.Count) return Result.Success();
        FilesJson = Serialize(kept.GroupBy(file => file.FieldId)
            .SelectMany(group => group.OrderBy(file => file.Position).Select((file, position) => file with { Position = position })).ToArray());
        SetReason(WhatsAppConversationalLoadErrors.FileUnavailable.Code, null, null);
        NextRevision(nowUtc, lifetimeHours);
        return Result.Success();
    }

    /// <summary>The person cancels the load in course (or paused); a confirmation already taken wins (rule 4).</summary>
    public Result Cancel(Guid? cancelledByUserId, DateTime nowUtc)
    {
        if (State is not (WhatsAppConversationalLoadState.InProgress or WhatsAppConversationalLoadState.Paused))
            return WhatsAppConversationalLoadErrors.NotInProgress;
        CancelledByUserId = cancelledByUserId;
        Finish(WhatsAppConversationalLoadState.Cancelled, nowUtc);
        return Result.Success();
    }

    /// <summary>CC-D9: an operator discards a load paused by Atención manual.</summary>
    public Result Discard(Guid operatorUserId, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(operatorUserId, Guid.Empty);
        return State == WhatsAppConversationalLoadState.Paused ? Cancel(operatorUserId, nowUtc) : WhatsAppConversationalLoadErrors.NotPaused;
    }

    /// <summary>The account of the conversation changed: the load ends without mixing the data of another person (rule 5).</summary>
    public Result EndForLink(DateTime nowUtc)
    {
        if (State is not (WhatsAppConversationalLoadState.InProgress or WhatsAppConversationalLoadState.Paused))
            return WhatsAppConversationalLoadErrors.NotInProgress;
        SetReason(WhatsAppConversationalLoadErrors.LinkChanged.Code, null, null);
        Finish(WhatsAppConversationalLoadState.Cancelled, nowUtc);
        return Result.Success();
    }

    /// <summary>
    /// CC-D7: one more message interpreted by the load's own turn, while it is active and under the cap of the agent's limits; false
    /// once the cap is reached, when the conversation goes to a person with the load in view.
    /// </summary>
    public bool CountInterpreted(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        if (!IsActive || InterpretedCount >= limit) return false;
        InterpretedCount++;
        return true;
    }

    /// <summary>CC-D9: Atención manual pauses a load in course; one being confirmed finishes first.</summary>
    public bool Pause()
    {
        if (State != WhatsAppConversationalLoadState.InProgress) return false;
        State = WhatsAppConversationalLoadState.Paused;
        return true;
    }

    /// <summary>
    /// Back to the assistant, the load goes on from its latest summary: same revision, same buttons, same expiry; its interpreted messages
    /// count from the start again (CC-D7).
    /// </summary>
    public bool Resume()
    {
        if (State != WhatsAppConversationalLoadState.Paused) return false;
        State = WhatsAppConversationalLoadState.InProgress;
        InterpretedCount = 0;
        return true;
    }

    /// <summary>
    /// CC-D8: a load in course or paused expires with its sealed time; one being confirmed, or whose confirmation gave up
    /// (<see cref="ReceiptUncertain"/>), does not, so its capture repeats.
    /// </summary>
    public bool Expire(DateTime nowUtc)
    {
        if (State is not (WhatsAppConversationalLoadState.InProgress or WhatsAppConversationalLoadState.Paused) || nowUtc < ExpiresAtUtc
            || ReceiptUncertain) return false;
        Finish(WhatsAppConversationalLoadState.Expired, nowUtc);
        return true;
    }

    private Error? Confirming(Guid receiptId) =>
        State != WhatsAppConversationalLoadState.Confirming ? WhatsAppConversationalLoadErrors.NotInProgress
        : receiptId != ReceiptId ? WhatsAppConversationalLoadErrors.ReceiptMismatch : null;

    private void NextRevision(DateTime nowUtc, int lifetimeHours)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(lifetimeHours, WhatsAppSettings.MinFlowSessionLifetimeHours);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(lifetimeHours, WhatsAppSettings.MaxFlowSessionLifetimeHours);
        Revision++;
        // What the revision before asked about a file is no longer the question.
        PendingJson = null;
        ReceiptId = Guid.CreateVersion7();
        ReceiptSpent = false;
        ReceiptIssuedAtUtc = nowUtc;
        LifetimeHours = lifetimeHours;
        ExpiresAtUtc = nowUtc.AddHours(lifetimeHours);
        UpdatedAtUtc = nowUtc;
    }

    private void Finish(WhatsAppConversationalLoadState state, DateTime nowUtc)
    {
        LeaveConfirming(state, nowUtc);
        ValuesJson = null;
        FilesJson = null;
        ReviewJson = null;
        PendingJson = null;
        FinishedAtUtc = nowUtc;
    }

    // Out of «confirmando» (or never in it): the tap, the sealed files and the failures belong to the receipt that was confirming.
    private void LeaveConfirming(WhatsAppConversationalLoadState state, DateTime nowUtc)
    {
        State = state;
        ConfirmingTapId = null;
        ConfirmingTapWaMessageId = null;
        ConfirmingFilesJson = null;
        ConfirmFailureCount = 0;
        ConfirmFirstFailureAtUtc = null;
        UpdatedAtUtc = nowUtc;
    }

    private static (Guid, int, Guid, string) Order(WhatsAppConversationalLoadFile file) => (file.FieldId, file.Position, file.MessageId, file.Type);

    private void SetReason(string reasonCode, Guid? fieldId, int? row)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reasonCode);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(reasonCode.Length, MaxReasonCodeLength);
        ReasonCode = reasonCode;
        ReasonFieldId = fieldId;
        ReasonRow = row;
    }

    private void ClearReason()
    {
        ReasonCode = null;
        ReasonFieldId = null;
        ReasonRow = null;
    }

    private static bool AreValid(IReadOnlyDictionary<string, string> values, IReadOnlyList<WhatsAppConversationalLoadFile> files) =>
        values.Count <= MaxValues && values.All(value => !string.IsNullOrWhiteSpace(value.Key) && value.Value is not null)
        && files.Count <= MaxFiles && files.All(file => file.FieldId != Guid.Empty && file.MessageId != Guid.Empty && file.Position >= 0
            && !string.IsNullOrWhiteSpace(file.Type) && file.Type.Length <= MaxFileTypeLength)
        && files.Select(file => file.MessageId).Distinct().Count() == files.Count
        && files.Select(file => (file.FieldId, file.Position)).Distinct().Count() == files.Count;

    // A question names its file and at most a load's files or questions, each once; using what was read needs what it read.
    private static bool IsValid(WhatsAppConversationalLoadPending pending) =>
        pending.MessageId != Guid.Empty && (pending.MessageId.HasValue || pending.Kind == WhatsAppConversationalLoadPendingKind.Remove)
        && pending.Choices.Count <= MaxFiles && pending.Choices.All(choice => choice != Guid.Empty) && pending.Choices.Distinct().Count() == pending.Choices.Count
        && (pending.Kind != WhatsAppConversationalLoadPendingKind.Use
            || pending.Values is { Count: > 0 and <= MaxValues } read && read.All(value => value.Key != Guid.Empty && value.Value is not null));

    private sealed record StoredReviewState(Guid[] Review, Guid[] Defaults);

    private static (IReadOnlyList<Guid> Review, IReadOnlyList<Guid> Defaults) ReadReviewState(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return ([], []);
        if (json.AsSpan().TrimStart().StartsWith("[", StringComparison.Ordinal))
            return (JsonSerializer.Deserialize<Guid[]>(json) ?? [], []);
        var state = JsonSerializer.Deserialize<StoredReviewState>(json);
        return (state?.Review ?? [], state?.Defaults ?? []);
    }

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value);
}
