namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// El comentario con la respuesta de quien pidió: su nombre (va arriba), el texto y la marca con la que se lo busca antes
/// de reintentar (<c>respuesta-&lt;id&gt;</c>). El <see cref="ToString"/> no muestra el nombre ni el texto.
/// </summary>
public sealed record HelpdeskCommentDraft(string AuthorName, string Text, string Marker)
{
    public override string ToString() => $"HelpdeskCommentDraft {{ Marker = {Marker}, Content = [REDACTED] }}";
}
