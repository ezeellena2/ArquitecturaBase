using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Configuration;

/// <summary>
/// Sin <c>Helpdesk:Jira:BaseUrl</c> el módulo está apagado y no se exige nada. Con ella, una URL https absoluta, el resto de
/// la conexión y la etiqueta de la instalación: a medias, la Api no arranca. Los mensajes nombran la clave, nunca el valor.
/// </summary>
internal sealed partial class HelpdeskOptionsValidator : IValidateOptions<HelpdeskOptions>
{
    public ValidateOptionsResult Validate(string? name, HelpdeskOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!options.IsEnabled)
        {
            return ValidateOptionsResult.Success;
        }

        var jira = options.Jira;
        var failures = new List<string>();

        if (!Uri.TryCreate(jira.BaseUrl, UriKind.Absolute, out var baseUrl) || baseUrl.Scheme != Uri.UriSchemeHttps)
        {
            failures.Add("Helpdesk:Jira:BaseUrl must be an absolute https URL, like https://<site>.atlassian.net.");
        }

        Require(failures, jira.ProjectKey, "Helpdesk:Jira:ProjectKey", "the key of the support project");
        Require(failures, jira.ProblemIssueTypeId, "Helpdesk:Jira:ProblemIssueTypeId", "the id of the issue type for a problem");
        Require(failures, jira.ImprovementIssueTypeId, "Helpdesk:Jira:ImprovementIssueTypeId", "the id of the issue type for an improvement");
        Require(failures, jira.AccountEmail, "Helpdesk:Jira:AccountEmail", "the email of the support account");
        Require(failures, jira.ApiToken, "Helpdesk:Jira:ApiToken", "the API token of the support account");

        if (options.CustomerLabel is null || !CustomerLabelFormat().IsMatch(options.CustomerLabel))
        {
            failures.Add("Helpdesk:CustomerLabel must be cliente-<short installation name>: 2 to 12 lowercase letters and digits, starting with a letter.");
        }

        if (options.RequestsPerHour is < 1 or > 100_000)
        {
            failures.Add("Helpdesk:RequestsPerHour must be between 1 and 100000.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static void Require(List<string> failures, string? value, string key, string meaning)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            failures.Add($"Missing {key}, {meaning}: Helpdesk:Jira:BaseUrl is set, and the module needs it.");
        }
    }

    [GeneratedRegex("^cliente-[a-z][a-z0-9]{1,11}$", RegexOptions.CultureInvariant)]
    private static partial Regex CustomerLabelFormat();
}
