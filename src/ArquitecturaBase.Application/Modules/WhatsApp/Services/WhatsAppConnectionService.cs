using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppConnectionService(IWhatsAppConnectionCache connection, IPhoneNumberParser phoneNumbers)
    : IWhatsAppConnectionService
{
    public async Task<Result<WhatsAppConnectionStatusResponse>> GetAsync(bool refresh, CancellationToken cancellationToken)
    {
        var result = await connection.ReadAsync(refresh, cancellationToken);
        if (result.IsFailure || result.Value.DisplayPhoneNumber is not { } display)
        {
            return result;
        }

        var digits = string.Concat(display.Where(char.IsAsciiDigit));
        var phone = phoneNumbers.Parse(null, "+" + digits);
        return phone.IsSuccess ? result.Value with { DisplayPhoneNumber = phoneNumbers.FormatInternational(phone.Value) } : result;
    }
}
