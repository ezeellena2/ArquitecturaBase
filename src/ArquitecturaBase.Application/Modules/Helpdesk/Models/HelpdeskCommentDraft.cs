using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// El comentario con la respuesta o la adhesión de alguien de la empresa: su nombre (y en una adhesión el correo, la pantalla, la
/// versión y el último error opcional), el texto y la marca con la que se lo busca antes de reintentar (<c>respuesta-&lt;id&gt;</c>).
/// El <see cref="ToString"/> no muestra el nombre, el correo ni el texto.
/// </summary>
public sealed record HelpdeskCommentDraft(
    string AuthorName,
    string Text,
    string Marker,
    HelpdeskReplyKind Kind = HelpdeskReplyKind.Reply,
    string? AuthorEmail = null,
    string? ScreenName = null,
    string? ScreenPath = null,
    string? AppVersion = null,
    string? LastTraceId = null)
{
    public override string ToString() => $"HelpdeskCommentDraft {{ Kind = {Kind}, Marker = {Marker}, Content = [REDACTED] }}";
}
