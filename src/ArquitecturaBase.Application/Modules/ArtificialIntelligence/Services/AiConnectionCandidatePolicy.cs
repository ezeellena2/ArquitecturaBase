using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
internal sealed class AiConnectionCandidatePolicy(IAiSecretProtector protector, IAiKeyRingReadiness keyRing)
{
    // I17, review: a copy whose key ring does not match the other copies' (or could not verify it yet) neither offers nor accepts what
    // needs the saved key, as with a key it cannot read: it would encrypt with a key the others do not have.
    public Task<bool> KeyRingMatchesAsync(CancellationToken cancellationToken) => keyRing.MatchesAsync(cancellationToken);

    // I4: the key of a provider this version does not know serves no other one and is never sent: keeping it drops it, as Remove does.
    // ADR 0046: the saved key serves only the provider and destination it was entered for; another one needs it entered again. The
    // destination is the normalized one (AiProviderEndpoint): an invalid one fails as EndpointInvalid before anything is encrypted.
    public Result<string?> Resolve(AiConnectionRow current, AiProvider provider, AiCredentialChange change, string? apiKey, string? endpoint = null)
    {
        if (change == AiCredentialChange.Keep && !AiProviders.IsSupported(current.Provider)) return Result.Success<string?>(null);
        var destination = AiProviderEndpoint.Normalize(provider, endpoint);
        if (destination.IsFailure) return destination.Error;
        if (change == AiCredentialChange.Keep && current.ProtectedApiKey is not null && provider != current.Provider)
            return AiConnectionErrors.ProviderChanged;
        if (change == AiCredentialChange.Keep && current.ProtectedApiKey is not null && !string.Equals(destination.Value, current.Endpoint, StringComparison.Ordinal))
            return AiConnectionErrors.EndpointChanged;
        return change switch
        {
            AiCredentialChange.Keep => Result.Success(current.ProtectedApiKey),
            AiCredentialChange.Remove => Result.Success<string?>(null),
            AiCredentialChange.Replace when !string.IsNullOrWhiteSpace(apiKey) =>
                Result.Success<string?>(protector.Protect(new AiCredentialScope(provider, destination.Value), apiKey)),
            _ => AiConnectionErrors.CredentialRequired,
        };
    }
    public Result<string> Reveal(AiCredentialScope scope, string? protectedApiKey)
    {
        if (protectedApiKey is null) return AiConnectionErrors.CredentialRequired;
        var key = protector.Unprotect(scope, protectedApiKey);
        return key is null ? AiConnectionErrors.CredentialUnavailable : Result.Success(key);
    }
    // I7: whether the saved key can be read here, probed locally without the provider and without its text. An unreadable key leaves
    // the assistant unavailable instead of accepting turns that would fail after taking their quota. A request probes the same saved
    // key once, however many offers ask (I7, review).
    public bool CanReveal(AiConnectionRow connection)
    {
        if (connection.ProtectedApiKey is not { } protectedApiKey) return false;
        if (probed is { } last && last.Scope == connection.Scope && string.Equals(last.ProtectedApiKey, protectedApiKey, StringComparison.Ordinal))
            return last.Readable;
        var readable = protector.CanUnprotect(connection.Scope, protectedApiKey);
        probed = (connection.Scope, protectedApiKey, readable);
        return readable;
    }
    private (AiCredentialScope Scope, string ProtectedApiKey, bool Readable)? probed;
    public Result<string> RevealCandidate(AiConnectionRow current, AiProvider provider, AiCredentialChange change, string? apiKey, string? endpoint = null)
    {
        if (change == AiCredentialChange.Replace)
        {
            var destination = AiProviderEndpoint.Normalize(provider, endpoint);
            if (destination.IsFailure) return destination.Error;
            return string.IsNullOrWhiteSpace(apiKey) ? AiConnectionErrors.CredentialRequired : Result.Success(apiKey);
        }
        var candidate = Resolve(current, provider, change, apiKey, endpoint);
        return candidate.IsFailure ? candidate.Error : Reveal(current.Scope, candidate.Value);
    }

    public Result ValidateSaved(AiConnectionRow current, AiProvider provider, string? endpoint = null)
    {
        var saved = Resolve(current, provider, AiCredentialChange.Keep, null, endpoint);
        if (saved.IsFailure) return saved.Error;
        if (saved.Value is null) return AiConnectionErrors.CredentialRequired;
        return CanReveal(current) ? Result.Success() : AiConnectionErrors.CredentialUnavailable;
    }
}
