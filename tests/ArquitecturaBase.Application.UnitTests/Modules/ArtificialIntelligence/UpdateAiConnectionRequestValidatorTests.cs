using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Validation;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed class UpdateAiConnectionRequestValidatorTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("es", AiProvider.AlibabaModelStudio, null, "Elegí una región de la lista.")]
    [InlineData("es", AiProvider.AlibabaModelStudio, "mars-1", "Elegí una región de la lista.")]
    [InlineData("en", AiProvider.AlibabaModelStudio, "mars-1", "Choose a region from the list.")]
    [InlineData("es", AiProvider.OpenAICompatible, null, "Ingresá una URL HTTPS pública, sin usuario, clave ni parámetros.")]
    [InlineData("es", AiProvider.OpenAICompatible, "http://llm.example.com/v1", "Ingresá una URL HTTPS pública, sin usuario, clave ni parámetros.")]
    [InlineData("en", AiProvider.OpenAICompatible, "https://192.168.1.10/v1", "Enter a public HTTPS URL, without user, password or parameters.")]
    [InlineData("es", AiProvider.Gemini, "https://generativelanguage.googleapis.com", "Este proveedor tiene un destino fijo y no lleva región ni URL.")]
    [InlineData("en", AiProvider.OpenAI, "https://api.openai.com/v1", "This provider has a fixed destination and does not take a region or URL.")]
    public async Task Endpoint_validation_gives_the_message_matching_the_provider_kind(string culture, AiProvider provider, string? endpoint, string expectedMessage)
    {
        using var scope = new CultureScope(culture);
        var updateValidator = new UpdateAiConnectionRequestValidator(new AiAssistantLimits());
        var listValidator = new ListAiModelsRequestValidator();

        var updateResult = await updateValidator.ValidateAsync(
            new UpdateAiConnectionRequest(provider, "gpt-5.1", AiCredentialChange.Replace, "fictional-key", true, 0, Guid.NewGuid()) { Endpoint = endpoint }, Ct);
        var listResult = await listValidator.ValidateAsync(
            new ListAiModelsRequest(provider, AiCredentialChange.Replace, "fictional-key", 0) { Endpoint = endpoint }, Ct);

        var updateFailure = Assert.Single(updateResult.Errors, failure => failure.PropertyName == nameof(UpdateAiConnectionRequest.Endpoint));
        var listFailure = Assert.Single(listResult.Errors, failure => failure.PropertyName == nameof(ListAiModelsRequest.Endpoint));
        Assert.Equal(expectedMessage, updateFailure.ErrorMessage);
        Assert.Equal(expectedMessage, listFailure.ErrorMessage);
    }
}
