namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>Tipos de aviso en vivo del módulo WhatsApp (ADR 0043). El id es siempre el del contacto.</summary>
public static class WhatsAppLiveNotices
{
    /// <summary>Cambió la fila de la conversación en la bandeja (y con ella su contenido): un mensaje nuevo, el contacto.</summary>
    public const string Chat = "whatsapp.chat";

    /// <summary>Cambió sólo el contenido de la conversación: estados de entrega, envíos en cola, formularios o el asistente.</summary>
    public const string Thread = "whatsapp.thread";

    /// <summary>Cambió lo leído por un operador: le llega sólo a él, porque sólo su bandeja cambia.</summary>
    public const string ReadState = "whatsapp.read-state";
}
