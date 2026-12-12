using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

[Collection(ApiTestGroup.Name)]
public sealed class AiAssistantTurnModuleSwitchTests(ApiFactory factory)
{
    [Fact]
    public Task A_queued_assistant_turn_notice_resumes_after_the_module_is_reenabled() =>
        ModuleMessageSwitchScenario.VerifyAsync(factory, "ArtificialIntelligence", new AiAssistantTurnPending(Guid.NewGuid()),
            (services, acknowledge) => services.Replace(ServiceDescriptor.Singleton<IAiAssistantTurnService>(new Probe(acknowledge))),
            TestContext.Current.CancellationToken);

    private sealed class Probe(Func<Task<TimeSpan?>> acknowledge) : IAiAssistantTurnService
    {
        public Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken) => acknowledge();
    }
}
