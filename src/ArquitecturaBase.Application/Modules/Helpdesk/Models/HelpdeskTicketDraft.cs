using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// El ticket que se crea para un pedido: el tipo (en Jira, «Error» o «Tarea»), el título, el texto de la persona, las
/// etiquetas (<c>cliente-&lt;nombre corto&gt;</c> y <c>pedido-&lt;id&gt;</c>) y el encabezado que va arriba del texto.
/// El <see cref="ToString"/> no muestra el texto, el nombre ni el correo.
/// </summary>
public sealed record HelpdeskTicketDraft(
    HelpdeskRequestType Type,
    string Title,
    string Description,
    IReadOnlyList<string> Labels,
    HelpdeskTicketHeader Header)
{
    /// <summary>La etiqueta que identifica el pedido en Jira: con ella, el envío busca el ticket antes de crear otro.</summary>
    public static string RequestLabel(Guid requestId) => $"pedido-{requestId:D}";

    public override string ToString() => $"HelpdeskTicketDraft {{ Type = {Type}, Labels = [{string.Join(", ", Labels)}] }}";
}

/// <summary>Quién pidió (nombre y correo), desde qué pantalla o canal, con qué versión y el último error que vio.</summary>
public sealed record HelpdeskTicketHeader(
    string RequesterName,
    string RequesterEmail,
    string ScreenName,
    string ScreenPath,
    string AppVersion,
    string? LastTraceId,
    HelpdeskRequestOrigin Origin = HelpdeskRequestOrigin.App)
{
    public override string ToString() =>
        $"HelpdeskTicketHeader {{ Requester = [REDACTED], Origin = {Origin}, ScreenPath = {ScreenPath}, AppVersion = {AppVersion}, LastTraceId = {LastTraceId} }}";
}
