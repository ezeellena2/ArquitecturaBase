using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations.Caching;

public interface IWhatsAppUsageCache
{
    bool IsConfigured { get; }

    Task<Result<WhatsAppPricingAnalytics>> ReadAsync(WhatsAppUsageRead request, CancellationToken cancellationToken);
}
