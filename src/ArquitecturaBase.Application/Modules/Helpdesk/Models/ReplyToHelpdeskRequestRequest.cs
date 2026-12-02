namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>La respuesta de quien pidió a lo que le contestó el soporte. El <see cref="ToString"/> no muestra el texto.</summary>
public sealed record ReplyToHelpdeskRequestRequest(string? Text)
{
    public override string ToString() => "ReplyToHelpdeskRequestRequest { Text = [REDACTED] }";
}
