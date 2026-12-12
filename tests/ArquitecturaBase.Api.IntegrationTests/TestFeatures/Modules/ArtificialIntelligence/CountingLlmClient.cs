using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence;

internal sealed class CountingLlmClient : ILlmClient
{
    public int Listings { get; private set; }
    public Error? ListingError { get; set; }

    public LlmModelsRequest? Last { get; private set; }

    public Task<Result<AiModelCatalog>> ListModelsAsync(LlmModelsRequest request, CancellationToken cancellationToken)
    {
        Listings++;
        Last = request;
        return Task.FromResult(ListingError is { } error
            ? Result.Failure<AiModelCatalog>(error)
            : Result.Success(new AiModelCatalog(true, [new("fictional-model", "Fictional model")])));
    }
}
