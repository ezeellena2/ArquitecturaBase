namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>La respuesta de quien pidió a lo que le contestó el soporte. El <see cref="ToString"/> no muestra el texto.</summary>
public sealed record ReplyToHelpdeskRequestRequest(string? Text)
{
    public override string ToString() => "ReplyToHelpdeskRequestRequest { Text = [REDACTED] }";
}

/// <summary>La respuesta a «¿Se arregló?» (fase 6, JT62): «Se arregló» con <see cref="Fixed"/>, o «Sigue pasando» con lo que sigue pasando.</summary>
public sealed record ConfirmHelpdeskRequestRequest(bool? Fixed, string? Text)
{
    public override string ToString() => $"ConfirmHelpdeskRequestRequest {{ Fixed = {Fixed}, Text = [REDACTED] }}";
}
