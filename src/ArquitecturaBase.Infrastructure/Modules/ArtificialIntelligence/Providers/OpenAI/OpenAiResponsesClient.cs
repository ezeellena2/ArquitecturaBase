using System.Net.Http.Headers;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.OpenAI;
/// <summary>OpenAI's catalog: one authenticated GET of <c>v1/models</c>, which lists every model of the account without pages.</summary>
internal sealed class OpenAiResponsesClient(HttpClient client, LlmHttpTransport transport) : ILlmProviderClient
{
    public AiProvider Provider => AiProvider.OpenAI;
    public async Task<Result<AiModelCatalog>> ListModelsAsync(LlmModelsRequest request, CancellationToken cancellationToken)
    {
        using var message = new HttpRequestMessage(HttpMethod.Get, "v1/models");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.ApiKey);
        var models = await transport.SendAsync(client, message, LlmModelCatalog.Parse, cancellationToken);
        return models.IsFailure ? models.Error : new AiModelCatalog(true, models.Value);
    }
}
