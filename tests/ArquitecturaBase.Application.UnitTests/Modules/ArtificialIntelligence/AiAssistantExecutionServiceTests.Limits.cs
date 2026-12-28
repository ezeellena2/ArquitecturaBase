using System.Globalization;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

// AB-352: a turn that stops here reads nothing and does not call the provider again.
public sealed partial class AiAssistantExecutionServiceTests
{
    private const string Clarification = """{"kind":"clarification","text":"Which role?","evidenceIds":[]}""";
    private static readonly AiAssistantLimits Limits = new();
    private static LlmToolCall Read(string callId = "call") => new(callId, "users.summary", "{}");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_expired_turn_or_an_oversized_request_never_calls_the_provider(bool expired)
    {
        var host = new Host();
        host.Client.OnSend = (_, _) => Task.FromResult<Result<LlmConversationResponse>>(new LlmConversationResponse("tools", [Read()], null, null));
        var context = host.Context();
        if (expired) host.Clock.Advance(TimeSpan.FromSeconds(Limits.RunningSeconds));
        else context = context with { ProviderRequest = context.ProviderRequest with { Messages = [new("user", new string('a', Limits.ContextBytes))] } };

        var result = await host.Service.CallProviderAsync(context, Ct);

        Assert.True(result.IsFailure);
        Assert.Equal((expired ? AiAssistantErrors.Expired : AiAssistantErrors.LimitExceeded).Code, result.Error.Code);
        if (!expired)
        {
            var limit = AiAssistantErrors.LimitOf(result.Error)!.Value;
            Assert.Equal((nameof(AiAssistantLimits.ContextBytes), (long)Limits.ContextBytes), (limit.Limit, limit.Maximum));
            Assert.True(limit.Size > Limits.ContextBytes);
        }
        Assert.Equal((0, 0), (host.Client.Calls, host.Queries.Calls));
    }

    [Theory]
    [InlineData("incomplete")]
    [InlineData("refusal")]
    [InlineData("withoutAction")]
    [InlineData("continuation")]
    public async Task An_unusable_answer_of_the_provider_ends_the_turn_with_its_reason(string reason)
    {
        var host = new Host();
        var (response, expected) = reason switch
        {
            "incomplete" => (new LlmConversationResponse("incomplete", [], null, null), AiAssistantErrors.ProviderIncomplete),
            "refusal" => (new LlmConversationResponse("refusal", [], null, null), AiAssistantErrors.ProviderRejected),
            "withoutAction" => (new LlmConversationResponse("tools", [], null, null), AiAssistantErrors.InvalidOutput),
            _ => (new LlmConversationResponse("tools", [Read()], new string('a', Limits.ContinuationBytes + 1), null), AiAssistantErrors.LimitExceeded)
        };

        var result = await host.Service.AdvanceAsync(host.Context(), response, Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(expected.Code, result.Error.Code);
        if (reason == "continuation")
            Assert.Equal((nameof(AiAssistantLimits.ContinuationBytes), Limits.ContinuationBytes + 1L, (long)Limits.ContinuationBytes), AiAssistantErrors.LimitOf(result.Error));
        Assert.Equal((0, 0), (host.Client.Calls, host.Queries.Calls));
    }

    [Theory]
    [InlineData("sameBatch")]
    [InlineData("empty")]
    [InlineData("skipped")]
    public async Task A_call_identifier_repeated_or_empty_is_rejected(string variant)
    {
        var host = new Host();
        var context = host.Context();
        if (variant == "skipped") context = context with { SkippedCallIds = ["call"] };
        var response = new LlmConversationResponse("tools", variant switch
        {
            "sameBatch" => [Read(), Read()],
            "empty" => [Read("")],
            _ => [Read()]
        }, null, null);

        var result = await host.Service.AdvanceAsync(context, response, Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AiAssistantErrors.InvalidOutput, result.Error);
        Assert.Equal((0, 0), (host.Client.Calls, host.Queries.Calls));
    }

    // The permission of the read is still there: only the assistant's was lost.
    [Fact]
    public async Task A_person_without_permission_stops_before_any_action()
    {
        var host = new Host();
        host.Permissions.Permissions[host.UserId] = ["users.read", "catalog.read"];

        var result = await host.Service.AdvanceAsync(host.Context(), new("tools", [Read()], null, null), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AiAssistantErrors.Forbidden, result.Error);
        Assert.Equal((0, 0), (host.Client.Calls, host.Queries.Calls));
    }

    // The limit is the turn's: what earlier steps called counts, and none of the batch runs.
    [Fact]
    public async Task More_actions_than_the_turn_allows_stop_it()
    {
        var host = new Host();
        var context = host.Context() with { ToolCalls = Limits.ToolCalls - 1 };

        var result = await host.Service.AdvanceAsync(context, new("tools", [Read("sixth"), Read("seventh")], null, null), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AiAssistantErrors.LimitExceeded, result.Error);
        Assert.Equal((0, 0), (host.Client.Calls, host.Queries.Calls));
    }

    // The turn is authorized with the permissions of its external tools: one already lost blocks it whole. One lost while another
    // tool of the batch runs rejects the action that needed it.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_external_tool_whose_permission_was_lost_is_rejected(bool duringTheBatch)
    {
        var host = new Host();
        var context = host.WithExternalTools(aliases: ["external_a", "external_b"]);
        void Revoke() => host.Permissions.Permissions[host.UserId] = [ArtificialIntelligencePermissions.AssistantUse, "users.read"];
        if (duringTheBatch) host.Queries.OnExecute = Revoke;
        else Revoke();

        var result = await host.Service.AdvanceAsync(context, new("tools",
            [new("first", "external_a", "{}"), new("second", "external_b", "{}")], null, null), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(duringTheBatch ? AiAssistantErrors.ToolRejected : AiAssistantErrors.ContentBlocked, result.Error);
        Assert.Equal(duringTheBatch ? ["external_a"] : [], host.Queries.ExternalNames);
        Assert.Equal((0, 0), (host.Client.Calls, host.Queries.Calls));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_answer_with_two_closings_or_another_action_is_rejected(bool twoClosings)
    {
        var host = new Host();
        var closing = new LlmToolCall("closing", "assistant_answer", Clarification);

        var result = await host.Service.AdvanceAsync(host.Context(),
            new("tools", [closing, twoClosings ? closing with { CallId = "again" } : Read()], null, null), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AiAssistantErrors.InvalidOutput, result.Error);
        Assert.Equal((0, 0), (host.Client.Calls, host.Queries.Calls));
    }

    [Fact]
    public async Task A_plain_answer_with_an_unknown_source_is_rejected()
    {
        var host = new Host();
        var read = await host.Service.AdvanceAsync(host.Context(), new("tools", [Read()], null, null), Ct);
        Assert.True(read.IsSuccess);
        var known = Assert.Single(read.Value.Context.Evidences).Id;
        LlmConversationResponse Answer(params Guid[] sources) => new("tools", [new("closing", "assistant_answer",
            $$"""{"kind":"answer","text":"There are 10 active users.","evidenceIds":["{{string.Join("\",\"", sources)}}"]}""")], null, null);
        Assert.True((await host.Service.AdvanceAsync(read.Value.Context, Answer(known), Ct)).IsSuccess);

        var result = await host.Service.AdvanceAsync(read.Value.Context, Answer(known, Guid.NewGuid()), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(AiAssistantErrors.InvalidOutput, result.Error);
        Assert.Equal((0, 1), (host.Client.Calls, host.Queries.Calls));
    }

    // The action runs in the turn's culture; the process keeps its own, whether the read throws or the next action is rejected.
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_failed_action_leaves_the_culture_of_the_process_as_it_was(bool preloaded, bool throws)
    {
        var process = CultureInfo.GetCultureInfo("fr-FR");
        CultureInfo.CurrentCulture = process;
        CultureInfo.CurrentUICulture = process;
        var host = new Host();
        var context = host.Context();
        var profile = context.ExecutionProfile!;
        if (preloaded)
            context = context with { ExecutionProfile = profile with { ChannelContext = profile.ChannelContext with
                { AllowedCapabilities = [], PreloadedCapabilities = [new("users.summary", 1), new("invented_tool", 1)] } } };
        (string, string)? during = null;
        host.Queries.OnExecute = () =>
        {
            during = (CultureInfo.CurrentCulture.Name, CultureInfo.CurrentUICulture.Name);
            if (throws) throw new InvalidOperationException("A fictional failure of the source.");
        };
        async Task<Error> RunAsync() => preloaded ? (await host.Engine.PreloadAsync(context, Ct)).Error
            : (await host.Service.AdvanceAsync(context, new("tools", [Read(), new("invented", "invented_tool", "{}")], null, null), Ct)).Error;

        if (throws) await Assert.ThrowsAsync<InvalidOperationException>(RunAsync);
        else Assert.Equal(AiAssistantErrors.ToolRejected, await RunAsync());

        Assert.Equal(("en", "en"), during);
        Assert.Equal((process, process), (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture));
    }
}
