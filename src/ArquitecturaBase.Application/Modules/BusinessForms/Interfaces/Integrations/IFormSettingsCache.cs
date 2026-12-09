namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;

public interface IFormSettingsCache
{
    Task InvalidateAsync(CancellationToken cancellationToken);
}
