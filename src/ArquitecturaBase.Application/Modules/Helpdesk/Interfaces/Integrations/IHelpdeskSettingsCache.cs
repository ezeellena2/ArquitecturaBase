namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;

public interface IHelpdeskSettingsCache
{
    Task InvalidateAsync();
}
