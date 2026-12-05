using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// El ticket que se crea para un pedido: el tipo (en Jira, «Error» o «Tarea»), el título, el texto de la persona, las
/// etiquetas (<c>cliente-&lt;nombre corto&gt;</c> y <c>pedido-&lt;id&gt;</c>), el encabezado que va arriba del texto y, en la
/// fase 5, la clasificación con IA (null mientras no se decidió: el ticket va sin ella).
/// El <see cref="ToString"/> no muestra el texto, el nombre ni el correo.
/// </summary>
public sealed record HelpdeskTicketDraft(
    HelpdeskRequestType Type,
    string Title,
    string Description,
    IReadOnlyList<string> Labels,
    HelpdeskTicketHeader Header,
    HelpdeskTicketClassification? Classification = null)
{
    /// <summary>La etiqueta que identifica el pedido en Jira: con ella, el envío busca el ticket antes de crear otro.</summary>
    public static string RequestLabel(Guid requestId) => $"pedido-{requestId:D}";

    /// <summary>La etiqueta que suma el ticket de un pedido «Sistema» (fase 6) a las de siempre.</summary>
    public const string SystemLabel = "origen-sistema";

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

/// <summary>
/// La clasificación con IA que lleva el ticket (fase 5): lo que eligió la IA o por qué sale sin clasificar. Lo elegido va en
/// los campos «Componentes» y «Prioridad» del alta; una y otra, en la línea «Clasificación» del encabezado.
/// </summary>
public abstract record HelpdeskTicketClassification
{
    private HelpdeskTicketClassification() { }

    /// <summary>
    /// Lo que eligió la IA entre las opciones de Jira: el componente y la prioridad, cada uno o ninguno, y el motivo. El
    /// <see cref="ToString"/> no muestra el motivo, que habla del pedido.
    /// </summary>
    public sealed record Classified(HelpdeskClassificationChoice? Component, HelpdeskClassificationChoice? Priority, string Reason)
        : HelpdeskTicketClassification
    {
        public override string ToString() => $"Classified {{ Component = {Component?.Id}, Priority = {Priority?.Id}, Reason = [REDACTED] }}";
    }

    /// <summary>El ticket sale sin componente ni prioridad, por <paramref name="Reason"/>.</summary>
    public sealed record Unclassified(HelpdeskUnclassifiedReason Reason) : HelpdeskTicketClassification;

    /// <summary>
    /// La clasificación que guardó el pedido, con el id y el nombre de lo elegido entre sus opciones: null mientras no se decidió
    /// (sin decidir o pedida).
    /// </summary>
    public static HelpdeskTicketClassification? Of(HelpdeskRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return request.ClassificationState switch
        {
            HelpdeskClassificationState.Classified => new Classified(
                Choice(request.ClassificationComponentId, request.ClassificationComponentName),
                Choice(request.ClassificationPriorityId, request.ClassificationPriorityName),
                request.ClassificationReason ?? throw new InvalidOperationException("A classified request keeps its reason.")),
            HelpdeskClassificationState.Unclassified => new Unclassified(
                request.UnclassifiedReason ?? throw new InvalidOperationException("An unclassified request keeps its reason.")),
            _ => null,
        };
    }

    private static HelpdeskClassificationChoice? Choice(string? id, string? name) =>
        id is null ? null : new HelpdeskClassificationChoice(id, name ?? throw new InvalidOperationException("A chosen option keeps its name."));
}

/// <summary>Un componente o una prioridad que eligió la IA: el id va en el campo del alta y el nombre, en el encabezado.</summary>
public sealed record HelpdeskClassificationChoice(string Id, string Name);
