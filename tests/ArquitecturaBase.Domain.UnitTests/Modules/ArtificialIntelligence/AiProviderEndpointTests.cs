using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Domain.UnitTests.Modules.ArtificialIntelligence;

public sealed class AiProviderEndpointTests
{
    [Theory]
    [InlineData(AiProvider.OpenAI)]
    [InlineData(AiProvider.Anthropic)]
    [InlineData(AiProvider.Gemini)]
    [InlineData(AiProvider.DeepSeek)]
    public void A_provider_with_a_fixed_destination_takes_no_endpoint(AiProvider provider)
    {
        Assert.True(AiProviderEndpoint.Normalize(provider, null).IsSuccess);
        Assert.Null(AiProviderEndpoint.Normalize(provider, "  ").Value);
        Assert.Equal(AiConnectionErrors.EndpointNotAllowed, AiProviderEndpoint.Normalize(provider, "https://api.example.com/v1").Error);
    }

    [Theory]
    [InlineData("ap-southeast-1")]
    [InlineData("cn-beijing")]
    [InlineData("cn-hongkong")]
    public void Model_Studio_takes_one_of_its_published_regions(string region)
    {
        Assert.Equal(region, AiProviderEndpoint.Normalize(AiProvider.AlibabaModelStudio, $" {region} ").Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("us-east-1-unknown")]
    [InlineData("https://dashscope-intl.aliyuncs.com/compatible-mode/v1")]
    public void Model_Studio_rejects_a_missing_or_unknown_region(string? region)
    {
        Assert.Equal(AiConnectionErrors.RegionInvalid, AiProviderEndpoint.Normalize(AiProvider.AlibabaModelStudio, region).Error);
    }

    [Theory]
    [InlineData("https://llm.example.com/v1/", "https://llm.example.com/v1")]
    [InlineData("HTTPS://LLM.Example.com:8443/api/v1", "https://llm.example.com:8443/api/v1")]
    [InlineData("https://llm.example.com", "https://llm.example.com")]
    public void A_compatible_service_takes_a_normalized_https_url(string url, string expected)
    {
        Assert.Equal(expected, AiProviderEndpoint.Normalize(AiProvider.OpenAICompatible, url).Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("http://llm.example.com/v1")]
    [InlineData("https://user:secret@llm.example.com/v1")]
    [InlineData("https://llm.example.com/v1?key=secret")]
    [InlineData("https://llm.example.com/v1#models")]
    [InlineData("https://localhost/v1")]
    [InlineData("https://127.0.0.1/v1")]
    [InlineData("https://10.0.0.8/v1")]
    [InlineData("https://192.168.1.10/v1")]
    [InlineData("https://169.254.169.254/latest")]
    [InlineData("https://[::1]/v1")]
    [InlineData("https://metadata.google.internal/v1")]
    [InlineData("llm.example.com/v1")]
    public void A_compatible_service_rejects_insecure_private_or_ambiguous_urls(string? url)
    {
        Assert.Equal(AiConnectionErrors.EndpointInvalid, AiProviderEndpoint.Normalize(AiProvider.OpenAICompatible, url).Error);
    }

    [Fact]
    public void A_compatible_url_is_limited_in_length()
    {
        var url = "https://llm.example.com/" + new string('a', AiProviderEndpoint.MaximumLength);
        Assert.Equal(AiConnectionErrors.EndpointInvalid, AiProviderEndpoint.Normalize(AiProvider.OpenAICompatible, url).Error);
    }
}

public sealed class AiModelIdentifierTests
{
    [Theory]
    [InlineData("~vendor/model-latest:free")]
    [InlineData("gpt-5.1")]
    [InlineData("claude-sonnet-4-5-20250929")]
    [InlineData("gemini-2.5-flash")]
    [InlineData("qwen3-max")]
    [InlineData("meta-llama/Llama-3.3-70B-Instruct:fireworks")]
    [InlineData("@cf/meta/llama-3.1-8b-instruct")]
    [InlineData("accounts/fireworks/models/qwen3+tools")]
    public void Real_identifiers_are_accepted(string model) => Assert.True(AiModelIdentifier.IsValid(model));

    [Theory]
    [InlineData("")]
    [InlineData(" model")]
    [InlineData("model name")]
    [InlineData("model\nname")]
    [InlineData("-model")]
    [InlineData("~")]
    [InlineData("~~vendor/model")]
    [InlineData("vendor/~alias")]
    [InlineData("modelo?x=1")]
    public void Ambiguous_identifiers_are_rejected(string model) => Assert.False(AiModelIdentifier.IsValid(model));

    [Fact]
    public void Identifiers_are_limited_to_one_hundred_fifty_characters()
    {
        Assert.True(AiModelIdentifier.IsValid(new string('a', 150)));
        Assert.False(AiModelIdentifier.IsValid(new string('a', 151)));
    }

    [Fact]
    public void Gemini_identifiers_are_kept_without_their_collection_prefix()
    {
        Assert.Equal("gemini-2.5-flash", AiModelIdentifier.Normalize(AiProvider.Gemini, " models/gemini-2.5-flash "));
        Assert.Equal("models/x", AiModelIdentifier.Normalize(AiProvider.OpenAICompatible, "models/x"));
    }
}
