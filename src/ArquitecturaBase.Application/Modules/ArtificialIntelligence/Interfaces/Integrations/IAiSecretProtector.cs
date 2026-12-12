using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;

/// <summary>
/// Encrypts the provider key for its scope: the provider and, when it has one, the destination (ADR 0046). Reading it for another
/// provider or another destination fails, so a key is never sent where it was not entered.
/// </summary>
public interface IAiSecretProtector
{
    string Protect(AiCredentialScope scope, string apiKey);
    string? Unprotect(AiCredentialScope scope, string protectedApiKey);
    bool CanUnprotect(AiCredentialScope scope, string protectedApiKey);
}
