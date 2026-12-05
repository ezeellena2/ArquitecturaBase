using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>Los valores de texto del tipo y del estado del pedido, que son el contrato con el front.</summary>
public static class HelpdeskRequestCodes
{
    public const string Problem = "problem";
    public const string Improvement = "improvement";
    public const string Sending = "sending";
    public const string Received = "received";
    public const string Failed = "failed";
    public const string InProgress = "inProgress";
    public const string Resolved = "resolved";
    public const string Deleted = "deleted";

    public const string Support = "support";
    public const string Requester = "requester";
    public const string MeToo = "meToo";
    public const string Fixed = "fixed";
    public const string StillHappening = "stillHappening";
    public const string Recurred = "recurred";
    public const string ReplySending = "sending";
    public const string ReplySent = "sent";
    public const string ReplyFailed = "failed";
    public const string App = "app";
    public const string WhatsApp = "whatsapp";
    public const string System = "system";

    /// <summary>El nombre de una persona como lo lleva el contrato: null, y no sale, si la cuenta no tiene nombre.</summary>
    public static string? ShownName(string? name) => string.IsNullOrWhiteSpace(name) ? null : name;

    public static string? DetailKind(HelpdeskReplyKind kind) => kind switch
    {
        HelpdeskReplyKind.MeToo => MeToo,
        HelpdeskReplyKind.Fixed => Fixed,
        HelpdeskReplyKind.StillHappening => StillHappening,
        HelpdeskReplyKind.Recurred => Recurred,
        HelpdeskReplyKind.Reply => null,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown reply kind."),
    };

    public static HelpdeskRequestOrigin? OriginOf(string? code) => code switch
    {
        App => HelpdeskRequestOrigin.App,
        WhatsApp => HelpdeskRequestOrigin.WhatsApp,
        _ => null,
    };

    public static string? DetailOrigin(HelpdeskRequestOrigin origin) => origin switch
    {
        HelpdeskRequestOrigin.WhatsApp => WhatsApp,
        HelpdeskRequestOrigin.System => System,
        HelpdeskRequestOrigin.App => null,
        _ => throw new ArgumentOutOfRangeException(nameof(origin), origin, "Unknown request origin."),
    };

    public static HelpdeskRequestType? TypeOf(string? code) => code switch
    {
        Problem => HelpdeskRequestType.Problem,
        Improvement => HelpdeskRequestType.Improvement,
        _ => null,
    };

    /// <summary>Si es uno de los seis estados que se ven (<see cref="Shown"/>) y sirve de filtro de la lista.</summary>
    public static bool IsShownState(string? code) => code is Sending or Received or InProgress or Resolved or Failed or Deleted;

    public static string Of(HelpdeskRequestType type) => type switch
    {
        HelpdeskRequestType.Problem => Problem,
        HelpdeskRequestType.Improvement => Improvement,
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Unknown request type."),
    };

    public static string Of(HelpdeskRequestState state) => state switch
    {
        HelpdeskRequestState.Sending => Sending,
        HelpdeskRequestState.Received => Received,
        HelpdeskRequestState.Failed => Failed,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown request state."),
    };

    public static string Of(HelpdeskReplyState state) => state switch
    {
        HelpdeskReplyState.Sending => ReplySending,
        HelpdeskReplyState.Sent => ReplySent,
        HelpdeskReplyState.Failed => ReplyFailed,
        _ => throw new ArgumentOutOfRangeException(nameof(state), state, "Unknown reply state."),
    };

    /// <summary>
    /// El estado que ve la persona: el del envío mientras el pedido no se recibió y, recibido, el del ticket en Jira (sin
    /// estado guardado es «Recibido»).
    /// </summary>
    public static string Shown(HelpdeskRequestState state, HelpdeskTicketStatus? ticketStatus) =>
        state == HelpdeskRequestState.Received
            ? ticketStatus switch
            {
                HelpdeskTicketStatus.InProgress => InProgress,
                HelpdeskTicketStatus.Done => Resolved,
                HelpdeskTicketStatus.Deleted => Deleted,
                _ => Received,
            }
            : Of(state);
}
