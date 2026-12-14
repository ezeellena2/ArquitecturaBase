using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// CC8-A (AB-338): the load in course of a conversation as the operator's chat reads it. <see cref="Uncertain"/> is one whose
/// confirmation gave up, which does not expire.
/// </summary>
public sealed record WhatsAppChatLoadRow(Guid LoadId, Guid DefinitionId, Guid VersionId, Guid ActorUserId, long Revision,
    WhatsAppConversationalLoadState State, DateTime CreatedAtUtc, DateTime ExpiresAtUtc, bool Uncertain,
    IReadOnlyDictionary<string, string> Values, IReadOnlyList<WhatsAppChatLoadFileRow> Files)
{
    public override string ToString() => "WhatsAppChatLoadRow { Content = [REDACTED] }";
}

/// <summary>A file of the load, as the message of the chat that brought it names it.</summary>
public sealed record WhatsAppChatLoadFileRow(Guid FieldId, int Position, bool IsPhoto, string? Name, DateTime ReceivedAtUtc)
{
    public override string ToString() => "WhatsAppChatLoadFileRow { Content = [REDACTED] }";
}

/// <summary>A tap on a summary while a person had the conversation: nothing was saved. The time is of its summary, when it is still known.</summary>
public sealed record WhatsAppChatLoadPausedTapRow(Guid MessageId, DateTime? SummaryAtUtc);

/// <summary>The tap that confirmed a load: the chat shows the response it saved, by its receipt.</summary>
public sealed record WhatsAppChatLoadSavedTapRow(Guid MessageId, Guid ReceiptId, DateTime TappedAtUtc);

public sealed record WhatsAppChatLoadMarksRow(IReadOnlyList<WhatsAppChatLoadPausedTapRow> Paused, IReadOnlyList<WhatsAppChatLoadSavedTapRow> Saved);

/// <summary>The strip above the thread (CC8-A): no values, so it is seen with whatsapp.read.</summary>
public sealed record WhatsAppChatLoadResponse(Guid LoadId, long Revision, string State, string Form, int RequiredFilled, int RequiredTotal,
    DateTime? ExpiresAtUtc);

/// <summary>«Ver la carga»: the questions of the latest revision. Without formrecords.read there are none.</summary>
public sealed record WhatsAppChatLoadDetailResponse(Guid LoadId, long Revision, string State, string Form, DateTime StartedAtUtc,
    DateTime? ExpiresAtUtc, bool CanReadFormRecords, IReadOnlyList<WhatsAppChatLoadQuestionResponse>? Questions)
{
    public override string ToString() => "WhatsAppChatLoadDetailResponse { Content = [REDACTED] }";
}

/// <summary>A question of the load with its value, as a saved response reads it, or its files.</summary>
public sealed record WhatsAppChatLoadQuestionResponse(Guid FieldId, string Key, string Type, string Label, object? Value,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<WhatsAppChatLoadFileResponse>? Files = null)
{
    public override string ToString() => "WhatsAppChatLoadQuestionResponse { Content = [REDACTED] }";
}

/// <summary>A photo has no name of its own: the chat names it by when it arrived.</summary>
public sealed record WhatsAppChatLoadFileResponse(
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Name,
    DateTime ReceivedAtUtc)
{
    public override string ToString() => "WhatsAppChatLoadFileResponse { Content = [REDACTED] }";
}

/// <summary>CC-D9: a tap on a summary that was only marked, with the time of that summary when it is still known.</summary>
public sealed record WhatsAppLoadTapResponse(
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    DateTime? SummaryAtUtc);
