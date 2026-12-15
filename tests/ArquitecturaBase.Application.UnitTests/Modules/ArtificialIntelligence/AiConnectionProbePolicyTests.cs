using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed class AiConnectionProbePolicyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Probe_requests_lookup_tool_first_and_answer_tool_second_while_keeping_both_definitions()
    {
        var client = new RecordingClient(
            new LlmConversationResponse("tools", [new("call-1", AiConnectionProbePolicy.LookupTool, """{"code":"ABC-123"}""")], """{"version":1}""", new(8, 3)),
            new LlmConversationResponse("tools", [new("call-2", AiConnectionProbePolicy.AnswerTool, """{"value":42}""")], """{"version":1}""", new(11, 4)));
        var policy = new AiConnectionProbePolicy(client, new AiAssistantLimits());
        var connection = new AiConnectionRow(AiProvider.OpenAI, "gpt-5.1", "protected:key", true, 1);

        var outcome = await policy.RunAsync(connection, "fictional-key", Ct);

        Assert.Equal((AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, AiConnectionCheckStep.Passed, (string?)null, false, 19L, 7L),
            (outcome.Connection, outcome.ToolCall, outcome.ToolResult, outcome.FailureCode, outcome.Uncertain, outcome.InputTokens!.Value, outcome.OutputTokens!.Value));
        Assert.Equal(2, client.Requests.Count);
        var first = client.Requests[0];
        var second = client.Requests[1];
        Assert.Equal(AiConnectionProbePolicy.LookupTool, first.PreferredToolName);
        Assert.Equal(AiConnectionProbePolicy.AnswerTool, second.PreferredToolName);
        Assert.Equal([AiConnectionProbePolicy.LookupTool, AiConnectionProbePolicy.AnswerTool], first.Tools.Select(tool => tool.Name));
        Assert.Equal([AiConnectionProbePolicy.LookupTool, AiConnectionProbePolicy.AnswerTool], second.Tools.Select(tool => tool.Name));
        Assert.Contains("plain text", first.SystemPrompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(AiConnectionProbePolicy.AnswerTool, first.SystemPrompt, StringComparison.Ordinal);
    }

    private sealed class RecordingClient(params Result<LlmConversationResponse>[] answers) : ILlmConversationClient
    {
        private readonly Queue<Result<LlmConversationResponse>> _answers = new(answers);
        public List<LlmConversationRequest> Requests { get; } = [];

        public Task<Result<LlmConversationResponse>> SendAsync(LlmConversationRequest request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            return Task.FromResult(_answers.Dequeue());
        }
    }
}
