using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace ArquitecturaBase.Api.Modules.Helpdesk.Routing;

/// <summary>
/// With the Jira connection off, removes every controller of the module while MVC builds its action descriptors, before
/// routes are mapped: its routes answer 404. AddHelpdeskApi registers it.
/// </summary>
public sealed class ConditionalHelpdeskRouteConvention(bool enabled) : IApplicationModelConvention
{
    private const string ModuleNamespace = "ArquitecturaBase.Api.Modules.Helpdesk";

    public void Apply(ApplicationModel application)
    {
        ArgumentNullException.ThrowIfNull(application);

        if (enabled)
        {
            return;
        }

        for (var index = application.Controllers.Count - 1; index >= 0; index--)
        {
            var controllerNamespace = application.Controllers[index].ControllerType.Namespace;
            if (controllerNamespace == ModuleNamespace || controllerNamespace?.StartsWith(ModuleNamespace + ".", StringComparison.Ordinal) == true)
            {
                application.Controllers.RemoveAt(index);
            }
        }
    }
}
