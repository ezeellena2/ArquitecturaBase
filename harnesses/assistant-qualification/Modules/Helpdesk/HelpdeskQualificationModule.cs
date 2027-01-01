using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using Microsoft.Extensions.Hosting;

namespace AssistantQualification;

internal static partial class QualificationHost
{
    static partial void AddSupportModule(HostApplicationBuilder builder) =>
        builder.Services.AddHelpdeskApplication().AddHelpdeskInfrastructure(builder.Configuration);

    static partial void AddSupportOverrides(Dictionary<string, string?> overrides)
    {
        // The keys of `HelpdeskOptions`, which the app validates at start: all of them fictitious, so no real Jira is reached.
        overrides["Helpdesk:Jira:BaseUrl"] = "https://qualification-jira.example.invalid";
        overrides["Helpdesk:Jira:AccountEmail"] = "qualification@example.invalid";
        overrides["Helpdesk:Jira:ApiToken"] = "qualification-fictitious-token";
        overrides["Helpdesk:Jira:ProjectKey"] = "SOP";
        overrides["Helpdesk:CustomerLabel"] = "cliente-calificacion";
        overrides["Helpdesk:Jira:ProblemIssueTypeId"] = "10001";
        overrides["Helpdesk:Jira:ImprovementIssueTypeId"] = "10002";
        overrides["Helpdesk:Worker:ProcessInBackground"] = "false";
    }
}

internal static partial class QualificationSupportRequests
{
    static partial void ResolveInstalledSupport(ref AssistantCapabilityReference? capability, List<string> permissions)
    {
        capability = new("helpdesk.propose-request", 1);
        permissions.Add(HelpdeskPermissions.Request);
    }
}
