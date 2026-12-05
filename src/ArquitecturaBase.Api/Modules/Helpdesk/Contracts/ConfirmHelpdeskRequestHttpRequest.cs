namespace ArquitecturaBase.Api.Modules.Helpdesk.Contracts;

/// <summary>
/// La respuesta a «¿Se arregló?» (fase 6), en JSON: <see cref="Fixed"/> verdadero es «Se arregló»; falso, «Sigue pasando» con lo
/// que sigue pasando en <see cref="Text"/>, hasta 4000 caracteres contando «Sigue pasando. ».
/// </summary>
public sealed record ConfirmHelpdeskRequestHttpRequest
{
    public bool? Fixed { get; init; }

    public string? Text { get; init; }

    public override string ToString() => $"ConfirmHelpdeskRequestHttpRequest {{ Fixed = {Fixed}, Text = [REDACTED] }}";
}
