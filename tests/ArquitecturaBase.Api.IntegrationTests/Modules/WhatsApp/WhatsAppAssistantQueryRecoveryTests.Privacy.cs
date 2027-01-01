using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Assistant;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.Identity;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Assistant;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

public sealed partial class WhatsAppAssistantQueryRecoveryTests
{
    [Theory]
    [InlineData(false, "current")]
    [InlineData(true, "current")]
    [InlineData(false, "withdraw")]
    [InlineData(true, "withdraw")]
    [InlineData(false, "revision")]
    [InlineData(true, "revision")]
    [InlineData(false, "permission")]
    [InlineData(true, "permission")]
    [InlineData(false, "refine")]
    [InlineData(true, "refine")]
    [InlineData(false, "retry")]
    [InlineData(true, "retry")]
    [InlineData(false, "codes")]
    [InlineData(true, "codes")]
    [InlineData(false, "correct")]
    [InlineData(true, "correct")]
    [InlineData(false, "ask")]
    [InlineData(true, "ask")]
    [InlineData(true, "metadata")]
    public Task Only_a_current_personal_read_reaches_the_provider_and_the_recipient(bool home, string scenario) =>
        CheckReadAsync(home, scenario, duringAnswer: false);

    [Theory]
    [InlineData("withdraw")]
    [InlineData("revision")]
    [InlineData("codes")]
    [InlineData("permission")]
    [InlineData("current")]
    [InlineData("ask")]
    public Task Home_checks_the_receipt_after_the_provider_has_seen_the_data_and_before_publishing(string scenario) =>
        CheckReadAsync(true, scenario, duringAnswer: true);

    private async Task CheckReadAsync(bool home, string scenario, bool duringAnswer)
    {
        var fixture = ApiTestModules.All.OfType<IPersonalReadFixture>().SingleOrDefault();
        Assert.SkipUnless(fixture is not null && factory.Services.GetService<ProcessNextAssistantTurn>() is not null,
            "Requires the installed assistant and personal read source.");
        using var provider = new PersonalReadProvider(scenario);
        IReadOnlyList<string>? sql = null;
        await using var host = await WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            sql = fixture.SimulateSql(services, PersonalReadProvider.Marker, scenario == "retry");
            services.AddHttpClient("AiAssistantOpenAI").ConfigurePrimaryHttpMessageHandler(() => provider);
            services.AddSingleton<IAssistantCapabilityExecutor>(sp =>
                new PersonalReadBarrier(ActivatorUtilities.CreateInstance<ScopedAssistantCapabilityExecutor>(sp), provider));
        }), realEngine: true);
        var revision = await ConfigureModelAsync(host);
        var north = await host.ScopeAsync(sp => fixture.AddAsync(sp, "north", 14330, Ct));
        var south = await host.ScopeAsync(sp => fixture.AddAsync(sp, "south", 14331, Ct));
        Assert.NotEqual(north.ConnectionId, south.ConnectionId);
        // Home must work even with drafting disabled on the channel.
        await SetDraftingAsync(host, !home);
        var allowed = scenario is "current" or "ask";
        var readStep = scenario switch
        {
            "metadata" or "codes" or "correct" or "ask" => 1,
            "refine" or "retry" => 4,
            _ => 3
        };
        var duringCorrection = !duringAnswer && scenario is "ask" or "correct";
        var barrier = duringAnswer || duringCorrection ? readStep + 1 : readStep;
        var checkedRead = false;
        provider.AfterReadAsync = async (context, result) =>
        {
            if (provider.Bodies.Count != readStep) return;
            var receipt = Assert.IsType<AssistantReadProposal>(result.Payload);
            if (provider.Clarifying)
            {
                Assert.Null(receipt.ConnectionId);
                Assert.Equal(["north", "south"], receipt.Metadata);
            }
            else
            {
                Assert.Equal((north.ConnectionId, north.Revision), (receipt.ConnectionId, receipt.Revision));
                if (scenario != "metadata")
                    Assert.Equal(PersonalReadProvider.Marker, Assert.Single(Assert.Single(Assert.Single(result.Evidences).Rows).Values).Value);
            }

            Task VerifyAsync(bool current) => host.ScopeAsync(async sp =>
            {
                var owner = Assert.Single(sp.GetServices<IAssistantCapabilitySource>().OfType<IAssistantPersonalReadSource>());
                Assert.Equal(current, await owner.CanDeliverAsync(context, receipt, Ct));
                Assert.Contains("south", await owner.ListSourceCodesAsync(Ct));
                Assert.Equal(current || scenario != "permission", await owner.CanDeliverAsync(context, south, Ct));
            });

            async Task ChangeAsync()
            {
                Assert.Equal(barrier, provider.Bodies.Count);
                await VerifyAsync(true);
                if (scenario == "permission")
                    await AssignRoleAsync(host, context.ActorUserId, home ? ["ai.assistant.use"] : ["formrecords.create"]);
                else if (!allowed)
                    await host.ScopeAsync(sp => fixture.ChangeAsync(sp, north, scenario == "revision", Ct));
                await VerifyAsync(allowed);
                checkedRead = true;
            }

            if (duringAnswer) provider.BeforeAnswerAsync = ChangeAsync;
            else if (duringCorrection) provider.BeforeCorrectionAsync = ChangeAsync;
            else await ChangeAsync();
        };

        // A later withdrawal must leave a legitimately published answer intact.
        Func<Task>? afterPublication = duringAnswer && allowed
            ? () => host.ScopeAsync(sp => fixture.ChangeAsync(sp, north, false, Ct)) : null;
        var turns = home ? await RunHomeAsync(host, fixture.Permission, revision, afterPublication) : [];
        var message = home ? null : await RunChannelAsync(host, fixture.Permission);

        Assert.True(checkedRead);
        var markers = provider.Bodies.Select(body => body.Contains(PersonalReadProvider.Marker, StringComparison.Ordinal)).ToArray();
        // Refinement starts after one authorized transmission. A SQL retry has sent only a hint.
        var expectedMarkers = new bool[barrier + (allowed && !duringAnswer ? 1 : 0)];
        if (expectedMarkers.Length == 4 && scenario != "retry") expectedMarkers[3] = true;
        Assert.Equal(expectedMarkers, markers);
        Assert.All(provider.Bodies, body =>
        {
            Assert.DoesNotContain(north.ConnectionId!.Value.ToString(), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("connectionId", body, StringComparison.OrdinalIgnoreCase);
        });
        if (provider.Clarifying && expectedMarkers.Length >= 2)
        {
            Assert.Contains("clarification", provider.Bodies[1], StringComparison.Ordinal);
            Assert.Contains("north", provider.Bodies[1], StringComparison.Ordinal);
            Assert.Contains("south", provider.Bodies[1], StringComparison.Ordinal);
        }
        Assert.Equal(scenario switch
        {
            "metadata" => ["search-north"],
            "refine" or "retry" => ["search-north", "describe-north", "query-north", "query-north"],
            _ when provider.Clarifying => [],
            _ => new[] { "search-north", "describe-north", "query-north" }
        }, sql);
        if (!home) Assert.Equal(allowed ? provider.Answer : Retry, message);
        else Assert.All(turns, turn =>
        {
            if (duringAnswer)
            {
                var usage = turn.GetProperty("usage");
                Assert.Equal(barrier * 10, usage.GetProperty("inputTokens").GetInt32());
                Assert.Equal(barrier * 2, usage.GetProperty("outputTokens").GetInt32());
            }
            AssertHomeTurn(turn, allowed ? provider : null, scenario == "permission");
        });
    }

    private static void AssertHomeTurn(JsonElement turn, PersonalReadProvider? published, bool permissionLost)
    {
        var evidences = turn.GetProperty("evidences").EnumerateArray();
        if (published is not null)
        {
            Assert.Equal("completed", turn.GetProperty("state").GetString());
            Assert.Equal(published.Answer, turn.GetProperty("answer").GetProperty("text").GetString());
            var rows = Assert.Single(evidences).GetProperty("rows").EnumerateArray();
            Assert.Equal(published.Clarifying ? ["north", "south"] : new[] { PersonalReadProvider.Marker },
                rows.Select(row => Assert.Single(row.GetProperty("values").EnumerateArray()).GetProperty("value").GetString()));
            return;
        }
        Assert.Equal("failed", turn.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, turn.GetProperty("answer").ValueKind);
        Assert.Empty(evidences);
        Assert.DoesNotContain(PersonalReadProvider.Marker, turn.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("north", turn.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(permissionLost ? "Ai.Assistant.ContentBlocked" : "Ai.Assistant.ToolRejected",
            turn.GetProperty("failure").GetProperty("code").GetString());
    }

    private static Task<RoleAssignment> AssignRoleAsync(WhatsAppAssistantScenario host, Guid actor, string[] permissions) =>
        host.InTransactionAsync(async sp =>
        {
            var role = "fixture-" + Guid.NewGuid().ToString("N");
            await sp.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            return await sp.GetRequiredService<IUserRepository>().SetRolesAsync(actor, [role], Ct);
        }, Ct);

    private static async Task<JsonElement[]> RunHomeAsync(WhatsAppAssistantScenario host, string permission, long revision,
        Func<Task>? afterPublication)
    {
        const string turns = "/api/ai/assistant/turns";
        var actor = await host.OperatorAsync(["ai.assistant.use", permission], Ct);
        using var client = host.Client(actor);
        var requestId = Guid.NewGuid();
        var request = new { requestId, question = "¿Qué etiqueta hay?", expectedConnectionRevision = revision };
        using var submitted = await client.PostAsJsonAsync(turns, request, Ct);
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        var conversationId = (await submitted.ReadJsonAsync()).GetProperty("conversationId").GetGuid();
        var next = host.Host.Services.GetRequiredService<ProcessNextAssistantTurn>();
        Assert.True(await next(Ct));
        var original = await ReadAsync();
        if (afterPublication is not null) await afterPublication();
        using var repeated = await client.PostAsJsonAsync(turns, request, Ct);
        Assert.Equal(HttpStatusCode.Accepted, repeated.StatusCode);
        var replay = await repeated.ReadJsonAsync();
        Assert.Equal(conversationId, replay.GetProperty("conversationId").GetGuid());
        Assert.Equal(requestId, replay.GetProperty("requestId").GetGuid());
        Assert.DoesNotContain(PersonalReadProvider.Marker, replay.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("north", replay.GetRawText(), StringComparison.Ordinal);
        Assert.False(await next(Ct));
        Assert.Empty(host.Cloud.Messages);
        JsonElement[] results = [.. original, .. await ReadAsync()];
        Assert.All(results, turn =>
        {
            Assert.Equal(requestId, turn.GetProperty("requestId").GetGuid());
            Assert.Equal(original[0].GetProperty("turnId").GetGuid(), turn.GetProperty("turnId").GetGuid());
        });
        return results;

        async Task<JsonElement[]> ReadAsync()
        {
            var detail = await client.GetFromJsonAsync<JsonElement>($"{turns}/{requestId}", Ct);
            var page = await client.GetFromJsonAsync<JsonElement>($"/api/ai/assistant/conversations/{conversationId}/turns", Ct);
            return [detail, Assert.Single(page.GetProperty("items").EnumerateArray())];
        }
    }

    private static async Task<string> RunChannelAsync(WhatsAppAssistantScenario host, string permission)
    {
        var person = await host.ContactAsync(Ct, automatic: true);
        await AssignRoleAsync(host, person.RecipientId, ["formrecords.create", permission]);
        host.Clock.Advance(WhatsAppAssistantAgentLimits.BurstQuiet);
        var processor = host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>();
        var next = host.Host.Services.GetRequiredService<ProcessNextAssistantTurn>();
        await processor.RunContactAsync(person.ContactId, Ct);
        Assert.True(await next(Ct));
        await processor.RunContactAsync(person.ContactId, Ct);
        await processor.RunContactAsync(person.ContactId, Ct);
        Assert.False(await next(Ct));
        var driver = new WhatsAppOutgoingDriver(host.Host.Services);
        await driver.ProcessContactAsync(person.ContactId, Ct);
        await driver.ProcessContactAsync(person.ContactId, Ct);
        var outgoing = await OutgoingAsync(host, person.ContactId);
        var message = Assert.IsType<WhatsAppTextMessage>(Assert.Single(host.Cloud.Messages));
        Assert.Equal(WhatsAppOutgoingMessageState.Accepted, outgoing.State);
        Assert.Equal(outgoing.Body, message.Body);
        return message.Body;
    }
}
