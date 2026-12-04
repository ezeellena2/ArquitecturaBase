namespace ArquitecturaBase.Api.Modules.Helpdesk.Contracts;

/// <summary>La adhesión a un pedido abierto con «A mí también me pasa»: texto opcional (hasta 4000), la pantalla y el último error opcional.</summary>
public sealed record JoinHelpdeskRequestHttpRequest
{
    public string? Text { get; init; }
    public string? ScreenName { get; init; }
    public string? ScreenPath { get; init; }
    public string? LastTraceId { get; init; }

    public override string ToString() =>
        $"JoinHelpdeskRequestHttpRequest {{ ScreenPath = {ScreenPath}, LastTraceId = {LastTraceId}, Content = [REDACTED] }}";
}
