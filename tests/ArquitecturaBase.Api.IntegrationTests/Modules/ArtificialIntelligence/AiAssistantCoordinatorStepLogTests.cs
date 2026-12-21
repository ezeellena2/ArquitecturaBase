using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Workers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

// AB-433, technical: what each step of a turn weighs and which budget cut it, in the coordinator's log, without content. No ApiFactory,
// database or provider: the services are the coordinator fixture and the clock is fake.
public sealed class AiAssistantCoordinatorStepLogTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_step_logs_its_bytes_and_tokens()
    {
        var clock = new FakeTimeProvider();
        var continuation = new string('x', 4321);
        var fixture = new AiAssistantProposalCoordinatorFixture(clock, null)
        {
            ProviderAnswer = new LlmConversationResponse("tools", [], continuation, new(1500, 80) { CachedInputTokens = 1024 })
            {
                RequestBytes = 9000, ResponseBytes = 2500,
            },
        };
        var log = new FakeLogger<AiAssistantCoordinator>();
        await using var services = Services(fixture);

        Assert.True(await Coordinator(services, clock, log).ProcessNextAsync(Ct, Ct));

        var step = Assert.Single(log.Collector.GetSnapshot(), entry => entry.Message.Contains("step 1", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Information, step.Level);
        Assert.Equal(
            $"Assistant turn {fixture.TurnId} step 1: sent 9000 bytes, received 2500, carries 4321; tokens: input 1500, cached 1024, output 80.",
            step.Message);
    }

    [Fact]
    public async Task A_cut_over_a_byte_budget_logs_the_budget_the_size_and_the_maximum()
    {
        var clock = new FakeTimeProvider();
        var fixture = new AiAssistantProposalCoordinatorFixture(clock, null)
        {
            ProviderError = AiAssistantErrors.LimitExceededBy("ContinuationBytes", 140000, 131072),
        };
        var log = new FakeLogger<AiAssistantCoordinator>();
        await using var services = Services(fixture);

        Assert.True(await Coordinator(services, clock, log).ProcessNextAsync(Ct, Ct));

        Assert.Equal(AiAssistantErrors.LimitExceeded.Code, fixture.FailureCode);
        var cut = Assert.Single(log.Collector.GetSnapshot(), entry => entry.Message.Contains("went over", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, cut.Level);
        Assert.Equal($"Assistant turn {fixture.TurnId} went over ContinuationBytes in step 1: 140000 bytes of 131072.", cut.Message);
    }

    private static ServiceProvider Services(AiAssistantProposalCoordinatorFixture fixture)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IAiAssistantDispatchService>(fixture);
        services.AddSingleton<IAiAssistantExecutionService>(fixture);
        services.AddSingleton<IAiAssistantReader>(fixture);
        return services.BuildServiceProvider();
    }

    private static AiAssistantCoordinator Coordinator(ServiceProvider services, FakeTimeProvider clock, ILogger<AiAssistantCoordinator> logger) =>
        new(services.GetRequiredService<IServiceScopeFactory>(), MatchingKeyRing.Instance, clock, Options.Create(new AiAssistantOptions()), logger);
}
