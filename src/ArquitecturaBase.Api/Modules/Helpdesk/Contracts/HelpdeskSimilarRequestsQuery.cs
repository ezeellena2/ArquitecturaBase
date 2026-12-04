namespace ArquitecturaBase.Api.Modules.Helpdesk.Contracts;

/// <summary>La búsqueda de pedidos parecidos en «Nuevo pedido» (<c>GET api/helpdesk/requests/similar?title=…</c>).</summary>
public sealed record HelpdeskSimilarRequestsQuery
{
    public string? Title { get; init; }

    public override string ToString() => "HelpdeskSimilarRequestsQuery { Title = [REDACTED] }";
}
