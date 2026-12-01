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

    public static HelpdeskRequestType? TypeOf(string? code) => code switch
    {
        Problem => HelpdeskRequestType.Problem,
        Improvement => HelpdeskRequestType.Improvement,
        _ => null,
    };

    public static HelpdeskRequestState? StateOf(string? code) => code switch
    {
        Sending => HelpdeskRequestState.Sending,
        Received => HelpdeskRequestState.Received,
        Failed => HelpdeskRequestState.Failed,
        _ => null,
    };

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
}
