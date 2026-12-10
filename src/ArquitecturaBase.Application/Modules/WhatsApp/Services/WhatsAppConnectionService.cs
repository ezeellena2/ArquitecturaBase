using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppConnectionService(IWhatsAppConnectionClient client, IPhoneNumberParser phoneNumbers)
    : IWhatsAppConnectionService
{
    public async Task<Result<WhatsAppConnectionStatusResponse>> GetAsync(CancellationToken cancellationToken)
    {
        var result = await client.ReadAsync(cancellationToken);
        if (result.IsFailure || result.Value.DisplayPhoneNumber is not { } display)
        {
            return result;
        }

        var digits = string.Concat(display.Where(char.IsAsciiDigit));
        var phone = phoneNumbers.Parse(null, "+" + digits);
        return phone.IsSuccess ? result.Value with { DisplayPhoneNumber = phoneNumbers.FormatInternational(phone.Value) } : result;
    }
}
