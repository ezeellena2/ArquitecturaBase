using System.Text.Json;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

// ADR 0046: the voluntary check of the saved connection, with fictional data, through the engine's own adapter: reserved before the
// provider, closed after it, never repeated.
public sealed class AiConnectionCheckServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_model_that_calls_the_tool_and_reads_its_result_passes_every_step()
    {
        var host = new Host();
        host.Client.Answers.Enqueue(Tools("probe_lookup", """{"code":"ABC-123"}""", 10, 4));
        host.Client.Answers.Enqueue(Tools("probe_answer", """{"value":42}""", 20, 3));

        var result = await host.Service.CheckAsync(new(Guid.NewGuid(), 2), Ct);

        Assert.True(result.IsSuccess, result.IsFailure ? result.Error.Code : null);
        Assert.Equal((AiConnectionCheckState.Passed, AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed),
            (result.Value.State, result.Value.Connection, result.Value.ToolCall, result.Value.ToolResult));
        Assert.Equal((30L, 7L), (result.Value.InputTokens!.Value, result.Value.OutputTokens!.Value));
        Assert.Equal(2, host.Work.Transactions);
        var first = host.Client.Requests[0];
        var second = host.Client.Requests[1];
        Assert.Equal(AiConnectionProbePolicy.LookupTool, first.PreferredToolName);
        Assert.Equal(AiConnectionProbePolicy.AnswerTool, second.PreferredToolName);
        Assert.Equal(("https://llm.example.com/v1", "fictional-key", "local-model"), (second.Endpoint, second.ApiKey, second.Model));
        var result42 = Assert.Single(second.ToolResults);
        Assert.Equal("probe_lookup", result42.Name);
        Assert.Equal(42, JsonDocument.Parse(result42.ResultJson).RootElement.GetProperty("value").GetInt32());
        Assert.DoesNotContain(host.Client.Requests, request => request.SystemPrompt.Contains("WhatsApp", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task A_model_that_answers_without_the_tool_fails_the_tool_call_after_reaching_the_provider()
    {
        var host = new Host();
        host.Client.Answers.Enqueue(Result.Success(new LlmConversationResponse("refusal", [], null, new(5, 1))));

        var result = await host.Service.CheckAsync(new(Guid.NewGuid(), 2), Ct);

        Assert.Equal((AiConnectionCheckState.Failed, AiConnectionCheckStep.Passed, AiConnectionCheckStep.Failed, AiConnectionCheckStep.NotRun),
            (result.Value.State, result.Value.Connection, result.Value.ToolCall, result.Value.ToolResult));
        Assert.Equal(AiAssistantErrors.ProviderRejected.Code, result.Value.FailureCode);
        Assert.Single(host.Client.Requests);
    }

    [Fact]
    public async Task A_wrong_final_answer_fails_the_tool_result()
    {
        var host = new Host();
        host.Client.Answers.Enqueue(Tools("probe_lookup", """{"code":"ABC-123"}""", 1, 1));
        host.Client.Answers.Enqueue(Tools("probe_answer", """{"value":41}""", 1, 1));

        var result = await host.Service.CheckAsync(new(Guid.NewGuid(), 2), Ct);

        Assert.Equal((AiConnectionCheckState.Failed, AiConnectionCheckStep.Failed), (result.Value.State, result.Value.ToolResult));
        Assert.Equal(AiAssistantErrors.InvalidOutput.Code, result.Value.FailureCode);
    }

    [Fact]
    public async Task A_rejected_key_fails_the_connection_with_its_code()
    {
        var host = new Host();
        host.Client.Answers.Enqueue(AiAssistantErrors.ProviderCredentialRejected);

        var result = await host.Service.CheckAsync(new(Guid.NewGuid(), 2), Ct);

        Assert.Equal((AiConnectionCheckState.Failed, AiConnectionCheckStep.Failed, AiConnectionCheckStep.NotRun),
            (result.Value.State, result.Value.Connection, result.Value.ToolCall));
        Assert.Equal(AiAssistantErrors.ProviderCredentialRejected.Code, result.Value.FailureCode);
    }

    [Fact]
    public async Task An_uncertain_call_is_recorded_and_the_same_request_never_calls_again()
    {
        var host = new Host();
        host.Client.Answers.Enqueue(AiAssistantErrors.ProviderUncertain);
        var request = new CheckAiConnectionRequest(Guid.NewGuid(), 2);

        var first = await host.Service.CheckAsync(request, Ct);
        var retry = await host.Service.CheckAsync(request, Ct);
        var read = await host.Service.GetAsync(request.RequestId, Ct);

        Assert.Equal(AiConnectionCheckState.Uncertain, first.Value.State);
        Assert.Equal(first.Value, retry.Value);
        Assert.Equal(first.Value, read.Value);
        Assert.Single(host.Client.Requests);
        Assert.Single(host.Store.Checks);
    }

    [Fact]
    public async Task A_second_check_waits_while_one_is_pending_and_a_stale_one_reads_uncertain()
    {
        var host = new Host();
        var pending = AiConnectionCheck.Start(Guid.NewGuid(), Guid.NewGuid(), AiProvider.OpenAICompatible, "local-model", null, 2, host.Clock.GetUtcNow().UtcDateTime);
        host.Store.Checks.Add(pending);

        var blocked = await host.Service.CheckAsync(new(Guid.NewGuid(), 2), Ct);
        host.Clock.Advance(AiConnectionCheck.Deadline + TimeSpan.FromSeconds(1));
        host.Client.Answers.Enqueue(AiAssistantErrors.ProviderUnavailable);
        var later = await host.Service.CheckAsync(new(Guid.NewGuid(), 2), Ct);

        Assert.Equal(AiConnectionCheckErrors.InProgress, blocked.Error);
        Assert.True(later.IsSuccess);
        Assert.Equal(AiConnectionCheckState.Uncertain, AiConnectionCheckResponse.Of(pending, host.Clock.GetUtcNow().UtcDateTime).State);
    }

    [Fact]
    public async Task A_stale_revision_a_missing_model_or_an_unreadable_key_call_nothing()
    {
        var host = new Host();
        Assert.Equal(AiConnectionErrors.RevisionConflict, (await host.Service.CheckAsync(new(Guid.NewGuid(), 1), Ct)).Error);
        host.Store.Connection = AiConnection.Create();
        host.Store.Connection.Update(AiProvider.Gemini, "gemini-2.5-flash", null, false);
        Assert.Equal(AiConnectionCheckErrors.ModelRequired, (await host.Service.CheckAsync(new(Guid.NewGuid(), 1), Ct)).Error);
        host.Store.Connection.Update(AiProvider.Gemini, "gemini-2.5-flash", FictionalCredentials.UnreadableKey, true);
        Assert.Equal(AiConnectionErrors.CredentialUnavailable, (await host.Service.CheckAsync(new(Guid.NewGuid(), 2), Ct)).Error);
        Assert.Empty(host.Client.Requests);
        Assert.Empty(host.Store.Checks);
    }

    [Fact]
    public async Task Without_a_session_nothing_is_reserved()
    {
        var host = new Host(signedIn: false);
        Assert.Equal(AiConnectionErrors.SessionRequired, (await host.Service.CheckAsync(new(Guid.NewGuid(), 2), Ct)).Error);
        Assert.Equal(0, host.Work.Transactions);
    }

    private static Result<LlmConversationResponse> Tools(string name, string arguments, long input, long output) =>
        new LlmConversationResponse("tools", [new($"call-{name}", name, arguments)], """{"version":1}""", new(input, output));

    private sealed class Host
    {
        public FakeUnitOfWork Work { get; } = new();
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 12, 12, 0, 0, TimeSpan.Zero));
        public Store Store { get; } = new();
        public ScriptedClient Client { get; } = new();
        public AiConnectionCheckService Service { get; }

        public Host(bool signedIn = true)
        {
            Store.Connection = AiConnection.Create();
            Store.Connection.Update(AiProvider.OpenAICompatible, "local-model", "protected:fictional-key", true, endpoint: "https://llm.example.com/v1");
            Store.Connection.Update(AiProvider.OpenAICompatible, "local-model", "protected:fictional-key", true, endpoint: "https://llm.example.com/v1");
            var credentials = FictionalCredentials.Policy;
            var steps = new AiConnectionCheckSteps(Work, Store, Store, credentials, Clock);
            var services = new ServiceCollection().AddScoped<IValidator<CheckAiConnectionRequest>, CheckAiConnectionRequestValidator>().BuildServiceProvider();
            Service = new AiConnectionCheckService(steps, Store, credentials, new AiConnectionProbePolicy(Client, new AiAssistantLimits()),
                new RequestValidator(services), new FakeCurrentUser { UserId = signedIn ? Guid.NewGuid() : null }, Clock,
                NullLogger<AiConnectionCheckService>.Instance);
        }
    }

    internal sealed class ScriptedClient : ILlmConversationClient
    {
        public Queue<Result<LlmConversationResponse>> Answers { get; } = new();
        public List<LlmConversationRequest> Requests { get; } = [];
        public Task<Result<LlmConversationResponse>> SendAsync(LlmConversationRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(Answers.Dequeue());
        }
    }

    internal sealed class Store : IAiConnectionRepository, IAiConnectionCheckRepository, IAiConnectionCheckReader
    {
        public AiConnection? Connection { get; set; }
        public List<AiConnectionCheck> Checks { get; } = [];
        public Task LockAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<AiConnection?> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Connection);
        public Task<AiConnectionChange?> GetChangeAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken) => Task.FromResult<AiConnectionChange?>(null);
        public void Add(AiConnection connection) => Connection = connection;
        public void AddChange(AiConnectionChange change) { }
        public Task DeleteExpiredChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<AiConnectionCheck?> GetAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(Checks.SingleOrDefault(x => x.OperatorId == operatorId && x.RequestId == requestId));
        public Task<bool> ExistsPendingAsync(DateTime sinceUtc, CancellationToken cancellationToken) =>
            Task.FromResult(Checks.Any(x => x.State == AiConnectionCheckState.Pending && x.StartedAtUtc >= sinceUtc));
        public void Add(AiConnectionCheck check) => Checks.Add(check);
        public Task DeleteStartedBeforeAsync(DateTime cutoffUtc, CancellationToken cancellationToken)
        {
            Checks.RemoveAll(x => x.StartedAtUtc < cutoffUtc);
            return Task.CompletedTask;
        }
        public Task<AiConnectionCheckRow?> FindAsync(Guid operatorId, Guid requestId, CancellationToken cancellationToken) =>
            Task.FromResult(Checks.SingleOrDefault(x => x.OperatorId == operatorId && x.RequestId == requestId) is { } check ? AiConnectionCheckRow.From(check) : null);
        public Task<AiConnectionCheckRow?> FindLatestAsync(long revision, CancellationToken cancellationToken) =>
            Task.FromResult(Checks.Where(x => x.ConnectionRevision == revision).OrderByDescending(x => x.StartedAtUtc).FirstOrDefault() is { } check
                ? AiConnectionCheckRow.From(check) : null);
    }
}
