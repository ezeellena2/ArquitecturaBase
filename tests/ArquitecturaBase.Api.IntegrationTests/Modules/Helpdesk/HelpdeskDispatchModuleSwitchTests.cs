using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskDispatchModuleSwitchTests(ApiFactory factory)
{
    [Fact]
    public Task A_queued_helpdesk_dispatch_notice_resumes_after_the_module_is_reenabled() =>
        ModuleMessageSwitchScenario.VerifyAsync(factory, "Helpdesk", new HelpdeskDispatchesPending(),
            (services, acknowledge) => services.Replace(ServiceDescriptor.Singleton<IHelpdeskDispatchRoundService>(new Probe(acknowledge))),
            TestContext.Current.CancellationToken);

    private sealed class Probe(Func<Task<TimeSpan?>> acknowledge) : IHelpdeskDispatchRoundService
    {
        public Task<TimeSpan?> RunAsync(Guid? classifiedRequestId, CancellationToken cancellationToken) => acknowledge();
    }
}
