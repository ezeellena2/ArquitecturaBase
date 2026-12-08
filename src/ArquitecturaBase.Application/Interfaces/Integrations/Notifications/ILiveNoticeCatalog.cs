namespace ArquitecturaBase.Application.Interfaces.Integrations.Notifications;

/// <summary>Catálogo validado de tipos de aviso en vivo del núcleo y de los módulos habilitados (ADR 0043).</summary>
public interface ILiveNoticeCatalog
{
    IReadOnlyCollection<string> Types { get; }

    bool Contains(string type);

    IReadOnlyCollection<string> RequiredPermissions(string type);
}
