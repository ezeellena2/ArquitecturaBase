using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

[Collection(ApiTestGroup.Name)]
public sealed class FormActionsModuleSwitchTests(ApiFactory factory)
{
    [Fact]
    public Task A_queued_form_action_notice_resumes_after_the_module_is_reenabled() =>
        ModuleMessageSwitchScenario.VerifyAsync(factory, "BusinessForms", new FormActionsPending(),
            (services, acknowledge) => services.Replace(ServiceDescriptor.Singleton<IFormActionRoundService>(new Probe(acknowledge))),
            TestContext.Current.CancellationToken);

    private sealed class Probe(Func<Task<TimeSpan?>> acknowledge) : IFormActionRoundService
    {
        public Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken) => acknowledge();
    }
}
