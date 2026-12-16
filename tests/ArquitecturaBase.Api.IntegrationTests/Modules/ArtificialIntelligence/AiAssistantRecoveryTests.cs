using System.Net;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

[Collection(ApiTestGroup.Name)]
public sealed class AiAssistantRecoveryTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_held_provider_does_not_poll_and_a_second_host_can_cancel_the_turn()
    {
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, "users.summary");
        await using var other = scenario.CreateAdditionalHost();
        using var client = other.CreateClient();
        var owner = Assert.Single(scenario.Client.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, owner);
        var listener = other.Services.GetRequiredService<RabbitDispatch>();
        using var ready = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        ready.CancelAfter(TimeSpan.FromSeconds(30));
        while ((await listener.CheckHealthAsync(new(), ready.Token)).Status != HealthStatus.Healthy)
            await Task.Delay(50, ready.Token);
        var hub = other.Services.GetRequiredService<ILiveNoticeHub>();
        await using var stream = hub.TryOpen(Guid.Parse(owner), new HashSet<string>(), null).Value;
        var requestId = Guid.NewGuid();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        scenario.Handler.HoldAnswer = async token =>
        {
            entered.TrySetResult();
            await released.Task.WaitAsync(token);
        };

        await scenario.SubmitAsync(requestId, "¿Cuántos usuarios activos hay?");
        using var capture = factory.CaptureSqlCommands();
        var processing = scenario.ProcessNextAsync();
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(15), Ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(10));
            await using var frames = stream.Frames.GetAsyncEnumerator(timeout.Token);
            // The claim and the first provider step both report progress without polling.
            for (var update = 0; update < 2; update++)
            {
                do { Assert.True(await frames.MoveNextAsync()); } while (frames.Current.Notice?.Id != requestId);
                Assert.Equal("ai.turn", frames.Current.Notice?.Type);
            }
            Assert.NotEmpty(capture.Commands);
            capture.Clear();
            for (var tick = 0; tick < 8; tick++)
            {
                factory.Clock.Advance(TimeSpan.FromMilliseconds(500));
                await Task.Delay(50, Ct);
            }
            capture.AssertDoesNotTouchTable("AiAssistantTurns");
            Assert.False(processing.IsCompleted);
            using var canceled = await client.PostAsync($"/api/ai/assistant/turns/{requestId}/cancel", null, Ct);
            Assert.Equal(HttpStatusCode.OK, canceled.StatusCode);
            Assert.True(await processing.WaitAsync(TimeSpan.FromSeconds(10), Ct));
            Assert.Single(scenario.Handler.Requests);
            using var recovered = await client.GetAsync($"/api/ai/assistant/turns/{requestId}", Ct);
            Assert.Equal("canceled", (await recovered.ReadJsonAsync()).GetProperty("state").GetString());
        }
        finally
        {
            released.TrySetResult();
            await processing.WaitAsync(TimeSpan.FromSeconds(15), Ct);
        }
    }

    [Fact]
    public async Task Retrying_result_persistence_does_not_repeat_provider_calls_and_GET_only_reads_confirmed_state()
    {
        var probe = new AiAssistantCoordinatorProbe();
        await using var scenario = await AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, "users.summary", probe.Register);
        var requestId = Guid.NewGuid();
        await scenario.SubmitAsync(requestId, "¿Cuántos usuarios activos hay?");
        var operation = scenario.ProcessNextAsync();
        await probe.CommitFailed.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        // Wake the injected retry clock after the committed result failed; no provider generation is scheduled again.
        for (var tick = 0; tick < 30 && !operation.IsCompleted; tick++)
        {
            factory.Clock.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(TimeSpan.FromMilliseconds(10), Ct);
        }
        Assert.True(await operation.WaitAsync(TimeSpan.FromSeconds(10), Ct));
        Assert.True(probe.OutsideTransaction);
        Assert.True(probe.DurablyReserved);
        Assert.Equal(2, probe.Calls);
        for (var read = 0; read < 3; read++)
        {
            using var recovered = await scenario.Client.GetAsync($"/api/ai/assistant/turns/{requestId}", Ct);
            Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
            var turn = await recovered.ReadJsonAsync();
            Assert.Equal("completed", turn.GetProperty("state").GetString());
            Assert.Equal("Usuarios cargados.", turn.GetProperty("answer").GetProperty("text").GetString());
            Assert.Single(turn.GetProperty("evidences").EnumerateArray());
        }
        Assert.Equal(2, probe.Calls);
    }
}
