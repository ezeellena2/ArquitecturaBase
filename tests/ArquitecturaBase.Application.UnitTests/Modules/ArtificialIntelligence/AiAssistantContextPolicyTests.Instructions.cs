using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Resources;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed partial class AiAssistantContextPolicyTests
{
    [Theory]
    [InlineData("es", true, 2, "Prompt.SystemV2", "Prompt.BusinessQuery")]
    [InlineData("en", true, 2, "Prompt.SystemV2", "Prompt.BusinessQuery")]
    [InlineData("es", true, 3, "Prompt.SystemV3", "Prompt.BusinessQueryV2")]
    [InlineData("en", true, 3, "Prompt.SystemV3", "Prompt.BusinessQueryV2")]
    [InlineData("es", false, 1, "Prompt.CapabilitiesV1", "Prompt.BusinessQuery")]
    [InlineData("en", false, 1, "Prompt.CapabilitiesV1", "Prompt.BusinessQuery")]
    [InlineData("es", false, 2, "Prompt.CapabilitiesV2", "Prompt.BusinessQueryV2")]
    [InlineData("en", false, 2, "Prompt.CapabilitiesV2", "Prompt.BusinessQueryV2")]
    public async Task A_personal_read_uses_and_withdraws_only_the_block_for_its_seal(
        string culture, bool home, int version, string systemKey, string queryKey)
    {
        var ct = TestContext.Current.CancellationToken;
        var (host, policy) = SnapshotBusinessQuery(culture, home, version);
        var prepared = await policy.PrepareAsync(host.Claim, ct);
        Assert.True(prepared.IsSuccess, prepared.IsFailure ? prepared.Error.Code : null);
        var context = prepared.Value;
        var request = context.ProviderRequest;
        var system = AssistantTexts.Prompt(systemKey, culture);
        Assert.Equal(system + "\n\n" + AssistantTexts.Prompt(queryKey, culture), request.SystemPrompt);
        Assert.Contains(request.Tools, tool => tool.Name == "business_query");
        Assert.Equal("Consulta anterior", request.Messages[0].Text);
        Assert.Equal("[business_query]", request.Messages[1].Text);
        Assert.DoesNotContain(request.Messages, message => message.Text.Contains("Dato que no vuelve", StringComparison.Ordinal));

        var scope = new AiAssistantStepScopePolicy(host.Guard, new([], host.Permissions, [new WithdrawnRead()]));
        var restricted = await scope.ProviderRequestAsync(context, ct);
        Assert.True(restricted.IsSuccess);
        Assert.Equal(system, restricted.Value.SystemPrompt);
        Assert.Equal(request.Tools.Where(tool => tool.Name != "business_query"), restricted.Value.Tools);
        Assert.Equal(request.Messages, restricted.Value.Messages);
        var continuing = context with { Claim = context.Claim with { ContinuingPersonalRead = true } };
        Assert.Equal(AiAssistantErrors.ToolRejected, (await scope.ProviderRequestAsync(continuing, ct)).Error);
    }

    [Theory]
    [InlineData("es", "denegación explícita", "funciones disponibles", "tu cuenta no tiene ese permiso")]
    [InlineData("en", "explicit denial", "available functions", "account does not have that permission")]
    public async Task Home_with_no_offered_action_does_not_infer_a_permission_denial(
        string culture, string denial, string available, string assumption)
    {
        var host = new Host(culture);
        var captured = CapturedHomeProfile(host);
        SealSnapshot(host, captured with { InstructionsVersion = 3, ChannelContext = captured.ChannelContext with
            { Culture = culture, AllowedTerminals = [new("assistant_answer", 2)] } });
        var prepared = await host.Policy.PrepareAsync(host.Claim, TestContext.Current.CancellationToken);
        Assert.True(prepared.IsSuccess, prepared.IsFailure ? prepared.Error.Code : null);
        var request = prepared.Value.ProviderRequest;
        Assert.Equal("assistant_answer", Assert.Single(request.Tools).Name);
        Assert.Contains(denial, request.SystemPrompt, StringComparison.Ordinal);
        Assert.Contains(available, request.SystemPrompt, StringComparison.Ordinal);
        Assert.DoesNotContain(assumption, request.SystemPrompt, StringComparison.Ordinal);
        Assert.DoesNotContain("business_query", request.SystemPrompt, StringComparison.Ordinal);
    }

    private sealed class WithdrawnRead : IAssistantPersonalReadGuard
    {
        public Task<bool> AllowsAsync(AssistantChannelContext context, CancellationToken ct) => Task.FromResult(false);
    }
}
