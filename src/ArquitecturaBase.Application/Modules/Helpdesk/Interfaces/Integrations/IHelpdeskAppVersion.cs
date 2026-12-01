namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;

/// <summary>La versión de la Api que va en cada pedido: el commit que Source Link suma después del «+» de su versión informativa.</summary>
public interface IHelpdeskAppVersion
{
    string Version { get; }
}
