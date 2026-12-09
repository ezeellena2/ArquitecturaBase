namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// El alta de un pedido como lo manda la pantalla: <see cref="Type"/> es <c>problem</c> o <c>improvement</c>, la pantalla es
/// la anterior a Soporte, <see cref="Captures"/> son las capturas en orden y <see cref="VideoKey"/> es la clave
/// opcional del video ya subido al Storage con el permiso de un solo uso. El nombre, el correo y la versión los pone el servidor.
/// </summary>
public sealed record CreateHelpdeskRequestRequest(
    string? Type,
    string? Title,
    string? Description,
    string? ScreenName,
    string? ScreenPath,
    string? LastTraceId,
    IReadOnlyList<HelpdeskCaptureUpload> Captures,
    string? VideoKey = null)
{
    public override string ToString() =>
        $"CreateHelpdeskRequestRequest {{ Type = {Type}, Captures = {Captures.Count}, HasVideo = {VideoKey is not null}, Content = [REDACTED] }}";
}

/// <summary>Una captura acotada del formulario. Abre un stream nuevo, posicionable, que el consumidor cierra.</summary>
public sealed record HelpdeskCaptureUpload(long Length, Func<Stream> OpenRead);
