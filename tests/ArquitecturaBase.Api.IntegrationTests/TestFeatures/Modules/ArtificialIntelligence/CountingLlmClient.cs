using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence;

internal sealed class CountingLlmClient : ILlmClient
{
    public int Listings { get; private set; }
    public int Tests { get; private set; }
    public Error? ListingError { get; set; }

    public Task<Result<IReadOnlyList<AiModelResponse>>> ListModelsAsync(LlmModelsRequest request, CancellationToken cancellationToken)
    {
        Listings++;
        return Task.FromResult(ListingError is { } error
            ? Result.Failure<IReadOnlyList<AiModelResponse>>(error)
            : Result.Success<IReadOnlyList<AiModelResponse>>([new("fictional-model", "Fictional model")]));
    }

    public Task<Result<LlmTestResponse>> TestAsync(LlmTestRequest request, CancellationToken cancellationToken)
    {
        Tests++;
        return Task.FromResult(Result.Success(new LlmTestResponse(17, 3)));
    }
}
