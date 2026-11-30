using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// La dirección de Jira prende el módulo: sin ella está apagado y la Api arranca; con ella, lo que falta o está mal frena
/// el arranque (ValidateOnStart). Los mensajes nombran la clave, nunca el valor.
/// </summary>
public sealed class HelpdeskOptionsValidatorTests
{
    private const string Token = "jira-token-that-never-shows";

    [Fact]
    public void Without_a_base_url_the_options_are_valid_and_the_module_is_off()
    {
        var options = new HelpdeskOptions();

        Assert.True(Validate(options).Succeeded);
        Assert.False(options.IsEnabled);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void A_blank_base_url_also_leaves_the_module_off_whatever_else_is_set(string baseUrl)
    {
        var options = new HelpdeskOptions { Jira = new HelpdeskJiraOptions { BaseUrl = baseUrl, ApiToken = Token }, CustomerLabel = "x" };

        Assert.True(Validate(options).Succeeded);
        Assert.False(options.IsEnabled);
    }

    [Fact]
    public void With_everything_the_options_are_valid_and_the_module_is_on()
    {
        var options = Complete();

        Assert.True(Validate(options).Succeeded);
        Assert.True(options.IsEnabled);
    }

    [Theory]
    [InlineData(nameof(HelpdeskJiraOptions.ProjectKey))]
    [InlineData(nameof(HelpdeskJiraOptions.ProblemIssueTypeId))]
    [InlineData(nameof(HelpdeskJiraOptions.ImprovementIssueTypeId))]
    [InlineData(nameof(HelpdeskJiraOptions.AccountEmail))]
    [InlineData(nameof(HelpdeskJiraOptions.ApiToken))]
    public void With_a_base_url_every_other_jira_value_is_required(string key)
    {
        foreach (var missing in new[] { null, "", " " })
        {
            var result = Validate(Complete() with { Jira = Without(Complete().Jira, key, missing) });

            Assert.True(result.Failed, key);
            Assert.Contains($"Helpdesk:Jira:{key}", result.FailureMessage, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("cliente-")]
    [InlineData("cliente-a")]
    [InlineData("cliente-1abc")]
    [InlineData("cliente-Ocha")]
    [InlineData("cliente-abcdefghijklm")]
    [InlineData("client-ocha")]
    [InlineData("cliente-ocha ")]
    [InlineData("cliente-oc-ha")]
    public void With_a_base_url_the_customer_label_must_be_cliente_and_the_short_installation_name(string? label)
    {
        var result = Validate(Complete() with { CustomerLabel = label });

        Assert.True(result.Failed, label);
        Assert.Contains("Helpdesk:CustomerLabel", result.FailureMessage, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("cliente-ab")]
    [InlineData("cliente-ocha")]
    [InlineData("cliente-a1b2c3d4e5f6")]
    public void A_customer_label_with_the_short_installation_name_is_valid(string label)
    {
        Assert.True(Validate(Complete() with { CustomerLabel = label }).Succeeded);
    }

    [Theory]
    [InlineData("http://soporte.atlassian.net")]
    [InlineData("soporte.atlassian.net")]
    [InlineData("/rest/api/3")]
    [InlineData("not a url")]
    public void With_a_base_url_it_must_be_an_absolute_https_url(string baseUrl)
    {
        var result = Validate(Complete() with { Jira = Complete().Jira with { BaseUrl = baseUrl } });

        Assert.True(result.Failed, baseUrl);
        Assert.Contains("Helpdesk:Jira:BaseUrl", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void A_failure_never_shows_the_token()
    {
        var result = Validate(Complete() with { CustomerLabel = null, Jira = Complete().Jira with { BaseUrl = "http://x" } });

        Assert.True(result.Failed);
        Assert.DoesNotContain(Token, result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void The_options_never_print_the_token()
    {
        var options = Complete();

        Assert.DoesNotContain(Token, options.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Token, options.Jira.ToString(), StringComparison.Ordinal);
        Assert.Contains("https://soporte.atlassian.net", options.Jira.ToString(), StringComparison.Ordinal);
    }

    private static Microsoft.Extensions.Options.ValidateOptionsResult Validate(HelpdeskOptions options) =>
        new HelpdeskOptionsValidator().Validate(name: null, options);

    private static HelpdeskOptions Complete() => new()
    {
        Jira = new HelpdeskJiraOptions
        {
            BaseUrl = "https://soporte.atlassian.net",
            ProjectKey = "SOP",
            ProblemIssueTypeId = "10001",
            ImprovementIssueTypeId = "10002",
            AccountEmail = "soporte@ejemplo.com",
            ApiToken = Token,
        },
        CustomerLabel = "cliente-ocha",
    };

    private static HelpdeskJiraOptions Without(HelpdeskJiraOptions jira, string key, string? value) => key switch
    {
        nameof(HelpdeskJiraOptions.ProjectKey) => jira with { ProjectKey = value },
        nameof(HelpdeskJiraOptions.ProblemIssueTypeId) => jira with { ProblemIssueTypeId = value },
        nameof(HelpdeskJiraOptions.ImprovementIssueTypeId) => jira with { ImprovementIssueTypeId = value },
        nameof(HelpdeskJiraOptions.AccountEmail) => jira with { AccountEmail = value },
        nameof(HelpdeskJiraOptions.ApiToken) => jira with { ApiToken = value },
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, null),
    };
}
