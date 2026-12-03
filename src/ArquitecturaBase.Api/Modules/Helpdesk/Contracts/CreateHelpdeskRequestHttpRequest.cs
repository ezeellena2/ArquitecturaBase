namespace ArquitecturaBase.Api.Modules.Helpdesk.Contracts;

/// <summary>
/// El alta en multipart: <see cref="Type"/> es <c>problem</c> o <c>improvement</c>; la pantalla, la anterior a Soporte
/// (nombre y ruta sin <c>?</c> ni <c>#</c>); <see cref="LastTraceId"/>, el traceId del último error que vio la persona, si
/// hubo uno; <see cref="Files"/>, las capturas en orden, y <see cref="VideoKey"/>, la clave opcional del video subido al Storage.
/// </summary>
public sealed record CreateHelpdeskRequestHttpRequest
{
    public string? Type { get; init; }
    public string? Title { get; init; }
    public string? Description { get; init; }
    public string? ScreenName { get; init; }
    public string? ScreenPath { get; init; }
    public string? LastTraceId { get; init; }
    public List<IFormFile> Files { get; init; } = [];
    public string? VideoKey { get; init; }

    public override string ToString() =>
        $"CreateHelpdeskRequestHttpRequest {{ Type = {Type}, Files = {Files.Count}, HasVideo = {VideoKey is not null}, Content = [REDACTED] }}";
}
