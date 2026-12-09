using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Application.Modules.WhatsApp.Configuration;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

internal sealed class WhatsAppFlowEnvironment(IOptions<WhatsAppOptions> options, IWhatsAppFlowProvider client, IWhatsAppSettingsReader settings)
    : IWhatsAppFlowEnvironment
{
    public async Task<TimeSpan> FindSessionLifetimeAsync(CancellationToken cancellationToken) =>
        TimeSpan.FromHours((await settings.FindCachedAsync(cancellationToken)).FlowSessionLifetimeHours);
    public bool IsConfigured => NumericId(options.Value.WabaId) && NumericId(options.Value.PhoneNumberId)
        && !string.IsNullOrWhiteSpace(options.Value.AccessToken) && options.Value.GraphApiVersion == WhatsAppFlowProfile.GraphApiVersion;
    public Result<WhatsAppFlowAccountContext> ConfiguredAccount()
    {
        if (!IsConfigured) return FlowErrors.AccountUnavailable;
        var settings = options.Value;
        return new WhatsAppFlowAccountContext(settings.WabaId!, settings.PhoneNumberId!, settings.GraphApiVersion, Fingerprint(settings));
    }
    public async Task<Result<WhatsAppFlowAccountContext>> VerifyAccountAsync(CancellationToken cancellationToken)
    {
        var account = ConfiguredAccount();
        if (account.IsFailure) return account;
        var membership = await client.VerifyPhoneAsync(account.Value.WabaId, account.Value.PhoneNumberId, cancellationToken);
        if (membership.IsFailure) return FlowErrors.AccountUnavailable;
        if (!membership.Value) return FlowErrors.AccountMismatch;
        return account;
    }
    internal static string Fingerprint(WhatsAppOptions settings)
    {
        var bytes = Encoding.UTF8.GetBytes($"{settings.WabaId}\n{settings.PhoneNumberId}\n{settings.GraphApiVersion}\n{WhatsAppFlowProfile.Revision}");
        try { return Convert.ToHexStringLower(SHA256.HashData(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
    private static bool NumericId(string? value) => value is { Length: > 0 and <= 64 } && value.All(character => character is >= '0' and <= '9');
}
