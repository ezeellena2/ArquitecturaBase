namespace ArquitecturaBase.Api.Modules.Helpdesk.Contracts;

/// <summary>Entrada opcional de <c>POST api/helpdesk/refresh</c>: con <c>requestId</c>, comprueba además si ese ticket sigue en Jira.</summary>
public sealed record RefreshHelpdeskHttpRequest(Guid? RequestId = null);
