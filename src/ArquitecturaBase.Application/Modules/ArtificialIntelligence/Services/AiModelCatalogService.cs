using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
// ADR 0046: the saved key goes only to its provider and destination; a candidate one, to the destination it travels with.
internal sealed class AiModelCatalogService(IAiConnectionReader reader, AiConnectionCandidatePolicy policy,
    ILlmClient client, IAiConnectionCache cache, IRequestValidator validator, ILogger<AiModelCatalogService> logger) : IAiModelCatalogService
{
    public Task<Result<AiModelsResponse>> ListModelsAsync(ListAiModelsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<AiModelsResponse>>(logger, "ListAiModels", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } error) return error;
            var current = await reader.FindAsync(cancellationToken);
            if (current.Revision != request.ExpectedRevision) return AiConnectionErrors.RevisionConflict;
            // OpenRouter publishes a public catalog. Never decrypt or forward the installation's key to browse it.
            if (request.Provider == AiProvider.OpenRouter)
            {
                var catalog = await client.ListModelsAsync(new(request.Provider, string.Empty), cancellationToken);
                return catalog.IsFailure ? catalog.Error : Response(request.Provider, current.Revision, catalog.Value);
            }
            if (request.CredentialChange == AiCredentialChange.Keep)
            {
                var validated = policy.ValidateSaved(current, request.Provider, request.Endpoint);
                if (validated.IsFailure) return validated.Error;
                var saved = await cache.ListSavedModelsAsync(request.Provider, current.Revision, cancellationToken);
                return saved.IsFailure ? saved.Error : Response(request.Provider, current.Revision, saved.Value);
            }
            var secret = policy.RevealCandidate(current, request.Provider, request.CredentialChange, request.ApiKey, request.Endpoint);
            if (secret.IsFailure) return secret.Error;
            var endpoint = AiProviderEndpoint.Normalize(request.Provider, request.Endpoint).Value;
            var result = await client.ListModelsAsync(new(request.Provider, secret.Value) { Endpoint = endpoint }, cancellationToken);
            return result.IsFailure ? result.Error : Response(request.Provider, current.Revision, result.Value);
        });
    }

    private static AiModelsResponse Response(AiProvider provider, long revision, AiModelCatalog catalog) =>
        new(provider, revision, catalog.Models) { CatalogAvailable = catalog.Available };
}
