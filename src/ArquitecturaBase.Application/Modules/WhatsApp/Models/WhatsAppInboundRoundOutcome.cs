namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>Cómo terminó la vuelta de la entrada de un contacto (ADR 0039).</summary>
public enum WhatsAppInboundRoundOutcome
{
    /// <summary>Corrió cada paso: lo que queda pendiente lo dicen los lectores.</summary>
    Done,

    /// <summary>Otro tenía el contacto (su lock no espera): no corrió ningún paso.</summary>
    Skipped,

    /// <summary>Un paso falló y lo registró; los demás siguieron.</summary>
    Failed,
}
