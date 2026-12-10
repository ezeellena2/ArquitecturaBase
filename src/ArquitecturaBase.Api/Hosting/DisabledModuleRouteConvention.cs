using Microsoft.AspNetCore.Mvc.ApplicationModels;

namespace ArquitecturaBase.Api.Hosting;

internal sealed class DisabledModuleRouteConvention(ModuleSwitches switches) : IApplicationModelConvention
{
    public void Apply(ApplicationModel application)
    {
        for (var index = application.Controllers.Count - 1; index >= 0; index--)
        {
            if (switches.BelongsToDisabledModule(application.Controllers[index].ControllerType.Namespace))
            {
                application.Controllers.RemoveAt(index);
            }
        }
    }
}
