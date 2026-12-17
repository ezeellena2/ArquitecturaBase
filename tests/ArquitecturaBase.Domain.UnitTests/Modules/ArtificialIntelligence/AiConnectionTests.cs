using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Domain.UnitTests.Modules.ArtificialIntelligence;

public sealed class AiConnectionTests
{
    [Fact]
    public void Only_changing_the_home_quota_keeps_the_assistant_revision_until_the_connection_changes()
    {
        var connection = AiConnection.Create();
        Assert.True(connection.Update(AiProvider.OpenAI, "model", "key", true).IsSuccess);
        foreach (var quota in new int?[] { 1, 37, null })
        {
            Assert.True(connection.Update(AiProvider.OpenAI, "model", "key", true, homeDailyQuota: quota, installationDailyQuota: 37).IsSuccess);
            Assert.Equal(quota, connection.HomeDailyQuota);
            Assert.Equal(1, connection.AssistantRevision);
        }
        Assert.Equal(4, connection.Revision);
        Assert.True(connection.Update(AiProvider.OpenAI, "model", "another-key", true, homeDailyQuota: 10, installationDailyQuota: 37).IsSuccess);
        Assert.Null(connection.AssistantRevision);
        Assert.Equal(5, connection.Revision);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(38)]
    public void An_invalid_home_quota_leaves_the_connection_unchanged(int quota)
    {
        var connection = AiConnection.Create();
        var result = connection.Update(AiProvider.OpenAI, "model", null, false, homeDailyQuota: quota, installationDailyQuota: 37);
        Assert.Equal(AiConnectionErrors.HomeDailyQuotaInvalid, result.Error);
        Assert.Null(connection.HomeDailyQuota);
        Assert.Equal(0, connection.Revision);
    }

    [Fact]
    public void Removing_the_credential_pauses_the_connection_and_advances_one_revision()
    {
        var connection = AiConnection.Create();
        Assert.True(connection.Update(AiProvider.OpenAI, "model", "ciphertext", true).IsSuccess);
        Assert.True(connection.Update(AiProvider.OpenAI, "model", null, false).IsSuccess);
        Assert.Null(connection.ProtectedApiKey);
        Assert.False(connection.Enabled);
        Assert.Equal(2, connection.Revision);
    }

    [Fact]
    public void An_enabled_connection_requires_a_credential_without_mutating_the_previous_state()
    {
        var connection = AiConnection.Create();
        var result = connection.Update(AiProvider.Anthropic, "model", null, true);
        Assert.Equal(AiConnectionErrors.CredentialRequired, result.Error);
        Assert.Equal(0, connection.Revision);
    }

    [Fact]
    public void The_model_is_trimmed_and_unknown_providers_are_rejected()
    {
        var connection = AiConnection.Create();
        Assert.True(connection.Update(AiProvider.Anthropic, "  model  ", null, false).IsSuccess);
        Assert.Equal("model", connection.Model);
        Assert.True(connection.Update((AiProvider)99, "model", null, false).IsFailure);
        Assert.Equal(AiProvider.Anthropic, connection.Provider);
        Assert.Equal(1, connection.Revision);
    }

    // RC1-A: Home conversations last 30 days unless the administrator shortens them, never beyond the installation's ceiling.
    [Fact]
    public void Home_conversations_last_thirty_days_until_the_administrator_shortens_them()
    {
        var connection = AiConnection.Create();
        Assert.Equal(30, connection.ConversationRetentionDays);

        Assert.True(connection.Update(AiProvider.OpenAI, "model", null, false, conversationRetentionDays: 7, conversationRetentionCeilingDays: 30).IsSuccess);

        Assert.Equal(7, connection.ConversationRetentionDays);
        Assert.Equal(1, connection.Revision);
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(31, 30)]
    [InlineData(11, 10)]
    public void A_retention_outside_one_and_the_ceiling_keeps_the_connection(int days, int ceiling)
    {
        var connection = AiConnection.Create();

        var result = connection.Update(AiProvider.Anthropic, "other", null, false, days, ceiling);

        Assert.Equal(AiConnectionErrors.RetentionInvalid, result.Error);
        Assert.Equal((AiProvider.OpenAI, "", 30, 0L), (connection.Provider, connection.Model, connection.ConversationRetentionDays, connection.Revision));
    }

    [Fact]
    public void A_connection_keeps_the_normalized_destination_its_provider_needs()
    {
        var connection = AiConnection.Create();

        Assert.True(connection.Update(AiProvider.OpenAICompatible, "local-model", "ciphertext", true, endpoint: "https://LLM.example.com/v1/").IsSuccess);
        Assert.Equal("https://llm.example.com/v1", connection.Endpoint);

        Assert.True(connection.Update(AiProvider.Gemini, "models/gemini-2.5-flash", null, false).IsSuccess);
        Assert.Null(connection.Endpoint);
        Assert.Equal("gemini-2.5-flash", connection.Model);
        Assert.Equal(2, connection.Revision);
    }

    [Theory]
    [InlineData(AiProvider.OpenAICompatible, null, "Ai.Connection.EndpointInvalid")]
    [InlineData(AiProvider.OpenAICompatible, "http://llm.example.com", "Ai.Connection.EndpointInvalid")]
    [InlineData(AiProvider.AlibabaModelStudio, null, "Ai.Connection.RegionInvalid")]
    [InlineData(AiProvider.DeepSeek, "https://api.deepseek.com", "Ai.Connection.EndpointNotAllowed")]
    public void A_missing_or_misplaced_destination_keeps_the_connection(AiProvider provider, string? endpoint, string expectedCode)
    {
        var connection = AiConnection.Create();

        var result = connection.Update(provider, "model", null, false, endpoint: endpoint);

        Assert.Equal(expectedCode, result.Error.Code);
        Assert.Equal(0, connection.Revision);
    }

    [Theory]
    [InlineData("model name")]
    [InlineData("-model")]
    public void An_ambiguous_model_identifier_keeps_the_connection(string model)
    {
        var connection = AiConnection.Create();
        Assert.Equal(AiConnectionErrors.Invalid, connection.Update(AiProvider.DeepSeek, model, null, false).Error);
        Assert.Equal(0, connection.Revision);
    }

    [Fact]
    public void Diagnostic_strings_do_not_expose_protected_credentials()
    {
        var connection = AiConnection.Create();
        connection.Update(AiProvider.OpenAI, "model", "secret-ciphertext", false);
        Assert.DoesNotContain("secret-ciphertext", connection.ToString(), StringComparison.Ordinal);
    }
}
