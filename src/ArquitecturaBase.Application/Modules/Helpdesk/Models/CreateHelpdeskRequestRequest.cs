namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// El alta de un pedido como lo manda el diálogo: <see cref="Type"/> es <c>problem</c> o <c>improvement</c>, la pantalla es
/// la anterior a Soporte y <see cref="Captures"/> son los bytes de cada captura, en orden. El tipo de cada una sale de sus
/// bytes. El nombre, el correo y la versión los pone el servidor.
/// </summary>
public sealed record CreateHelpdeskRequestRequest(
    string? Type,
    string? Title,
    string? Description,
    string? ScreenName,
    string? ScreenPath,
    string? LastTraceId,
    IReadOnlyList<byte[]> Captures)
{
    public override string ToString() => $"CreateHelpdeskRequestRequest {{ Type = {Type}, Captures = {Captures.Count}, Content = [REDACTED] }}";
}
