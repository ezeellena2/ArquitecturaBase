namespace ArquitecturaBase.Api.Modules.Helpdesk.Contracts;

/// <summary>La respuesta de quien pidió, en JSON: <see cref="Text"/>, hasta 4000 caracteres.</summary>
public sealed record ReplyToHelpdeskRequestHttpRequest
{
    public string? Text { get; init; }

    public override string ToString() => "ReplyToHelpdeskRequestHttpRequest { Text = [REDACTED] }";
}
