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

    /// <summary>The setting sealed with the last change, which the notice of the expiry names.</summary>
    public int LifetimeHours { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
    public DateTime CreatedAtUtc { get; private set; }
    public DateTime UpdatedAtUtc { get; private set; }

    /// <summary>The tap on «Confirmar» that took the receipt, and its id at Meta: completing the confirmation answers it and marks it.</summary>
    public Guid? ConfirmingTapId { get; private set; }
    public string? ConfirmingTapWaMessageId { get; private set; }
    public Guid? RecordId { get; private set; }
    public long? RecordNumber { get; private set; }

    /// <summary>Why the load went back in course or ended: the code the owner gave, or one of the load's, with its question and item.</summary>
    public string? ReasonCode { get; private set; }
    public Guid? ReasonFieldId { get; private set; }
    public int? ReasonRow { get; private set; }

    /// <summary>Who discarded it from Atención manual; null when the person cancelled it.</summary>
    public Guid? CancelledByUserId { get; private set; }
    public DateTime? FinishedAtUtc { get; private set; }

    public IReadOnlyDictionary<string, string> Values => ValuesJson is null
        ? new Dictionary<string, string>(StringComparer.Ordinal)
        : JsonSerializer.Deserialize<Dictionary<string, string>>(ValuesJson)!;

    public IReadOnlyList<WhatsAppConversationalLoadFile> Files => FilesJson is null
        ? [] : JsonSerializer.Deserialize<WhatsAppConversationalLoadFile[]>(FilesJson)!;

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

    /// <summary>The values and files of a new summary: another revision, with its receipt and the expiry of the setting of now.</summary>
    public Result Propose(IReadOnlyDictionary<string, string> values, IReadOnlyList<WhatsAppConversationalLoadFile> files, DateTime nowUtc, int lifetimeHours)
    {
        if (State != WhatsAppConversationalLoadState.InProgress) return WhatsAppConversationalLoadErrors.NotInProgress;
        if (nowUtc >= ExpiresAtUtc) return WhatsAppConversationalLoadErrors.Expired;
        if (!AreValid(values, files)) return WhatsAppConversationalLoadErrors.InvalidValues;
        var json = Serialize(values);
        if (json.Length > MaxValuesJsonLength) return WhatsAppConversationalLoadErrors.InvalidValues;
        ValuesJson = json;
        FilesJson = Serialize(files);
        ClearReason();
        NextRevision(nowUtc, lifetimeHours);
        return Result.Success();
    }

    /// <summary>Step 1 of confirming: «Confirmar» of the latest summary, before its time runs out, takes the receipt of its revision.</summary>
    public Result BeginConfirm(long revision, Guid tapId, string tapWaMessageId, DateTime nowUtc)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(tapId, Guid.Empty);
        ArgumentException.ThrowIfNullOrWhiteSpace(tapWaMessageId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(tapWaMessageId.Length, WhatsAppMessage.MaxWaMessageIdLength);
        if (State != WhatsAppConversationalLoadState.InProgress) return WhatsAppConversationalLoadErrors.NotInProgress;
        if (revision != Revision) return WhatsAppConversationalLoadErrors.StaleSummary;
        if (nowUtc >= ExpiresAtUtc) return WhatsAppConversationalLoadErrors.Expired;
        State = WhatsAppConversationalLoadState.Confirming;
        ConfirmingTapId = tapId;
        ConfirmingTapWaMessageId = tapWaMessageId;
        UpdatedAtUtc = nowUtc;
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
    /// Step 3: the owner did not save it. The load goes back in course with the reason, in the same revision: the receipt keeps the
    /// rejection, so «Confirmar» again repeats it, and the next summary is another revision with another receipt.
    /// </summary>
    public Result Reject(Guid receiptId, string reasonCode, Guid? fieldId, int? row, DateTime nowUtc)
    {
        if (Confirming(receiptId) is { } error) return error;
        SetReason(reasonCode, fieldId, row);
        State = WhatsAppConversationalLoadState.InProgress;
        ClearConfirmingTap();
        UpdatedAtUtc = nowUtc;
        return Result.Success();
    }

    /// <summary>
    /// CC-D10: the form is conversed in another version. The load goes to it with the answers of the questions that follow, in another
    /// revision; asking what is new is the conversation's.
    /// </summary>
    public Result MoveToVersion(Guid receiptId, Guid versionId, IReadOnlyDictionary<string, string> keptValues,
        IReadOnlyCollection<Guid> keptFileFieldIds, string reasonCode, DateTime nowUtc, int lifetimeHours)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(versionId, Guid.Empty);
        if (Confirming(receiptId) is { } error) return error;
        var files = Files.Where(file => keptFileFieldIds.Contains(file.FieldId)).ToArray();
        if (!AreValid(keptValues, files)) return WhatsAppConversationalLoadErrors.InvalidValues;
        VersionId = versionId;
        ValuesJson = Serialize(keptValues);
        FilesJson = Serialize(files);
        SetReason(reasonCode, null, null);
        State = WhatsAppConversationalLoadState.InProgress;
        ClearConfirmingTap();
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

    /// <summary>CC-D9: Atención manual pauses a load in course; one being confirmed finishes first.</summary>
    public bool Pause()
    {
        if (State != WhatsAppConversationalLoadState.InProgress) return false;
        State = WhatsAppConversationalLoadState.Paused;
        return true;
    }

    /// <summary>Back to the assistant, the load goes on from its latest summary: same revision, same buttons, same expiry.</summary>
    public bool Resume()
    {
        if (State != WhatsAppConversationalLoadState.Paused) return false;
        State = WhatsAppConversationalLoadState.InProgress;
        return true;
    }

    /// <summary>CC-D8: a load in course or paused expires with its sealed time; one being confirmed does not, so its capture repeats.</summary>
    public bool Expire(DateTime nowUtc)
    {
        if (State is not (WhatsAppConversationalLoadState.InProgress or WhatsAppConversationalLoadState.Paused) || nowUtc < ExpiresAtUtc) return false;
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
        ReceiptId = Guid.CreateVersion7();
        ReceiptIssuedAtUtc = nowUtc;
        LifetimeHours = lifetimeHours;
        ExpiresAtUtc = nowUtc.AddHours(lifetimeHours);
        UpdatedAtUtc = nowUtc;
    }

    private void Finish(WhatsAppConversationalLoadState state, DateTime nowUtc)
    {
        State = state;
        ValuesJson = null;
        FilesJson = null;
        ClearConfirmingTap();
        UpdatedAtUtc = nowUtc;
        FinishedAtUtc = nowUtc;
    }

    private void ClearConfirmingTap()
    {
        ConfirmingTapId = null;
        ConfirmingTapWaMessageId = null;
    }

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

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value);
}
