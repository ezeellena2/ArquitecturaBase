namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>La adhesión a un pedido abierto con «A mí también me pasa». El <see cref="ToString"/> no muestra el texto.</summary>
public sealed record JoinHelpdeskRequestRequest(string? Text, string? ScreenName, string? ScreenPath, string? LastTraceId)
{
    public override string ToString() =>
        $"JoinHelpdeskRequestRequest {{ ScreenPath = {ScreenPath}, LastTraceId = {LastTraceId}, Text = [REDACTED] }}";
}
