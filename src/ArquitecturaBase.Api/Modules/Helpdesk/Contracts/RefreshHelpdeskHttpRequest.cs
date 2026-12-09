namespace ArquitecturaBase.Api.Modules.Helpdesk.Contracts;

/// <summary>Entrada opcional de <c>POST api/helpdesk/refresh</c>: con <c>requestId</c>, incluye un pedido visible; con <c>statusOnly</c>, responde el estado guardado.</summary>
public sealed record RefreshHelpdeskHttpRequest(Guid? RequestId = null, bool StatusOnly = false);
