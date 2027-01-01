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
    public async Task Only_a_current_personal_read_reaches_the_provider_and_the_recipient(bool home, string scenario)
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
        var barrier = scenario switch
        {
            "metadata" or "codes" => 1,
            "correct" or "ask" => 2,
            "refine" or "retry" => 4,
            _ => 3
        };
        var checkedRead = false;
        provider.AfterReadAsync = async (context, result) =>
        {
            if (provider.Bodies.Count != (provider.Clarifying ? 1 : barrier)) return;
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

            if (scenario is "ask" or "correct") provider.BeforeCorrectionAsync = ChangeAsync;
            else await ChangeAsync();
        };

        var delivered = home
            ? await RunHomeAsync(host, fixture.Permission, revision)
            : await RunChannelAsync(host, fixture.Permission);

        Assert.True(checkedRead);
        var markers = provider.Bodies.Select(body => body.Contains(PersonalReadProvider.Marker, StringComparison.Ordinal)).ToArray();
        // Refinement starts after one authorized transmission. A SQL retry has sent only a hint.
        var expectedMarkers = new bool[barrier + (allowed ? 1 : 0)];
        if (scenario is "current" or "refine") expectedMarkers[3] = true;
        Assert.Equal(expectedMarkers, markers);
        Assert.All(provider.Bodies, body =>
        {
            Assert.DoesNotContain(north.ConnectionId!.Value.ToString(), body, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("connectionId", body, StringComparison.OrdinalIgnoreCase);
        });
        if (provider.Clarifying && scenario != "codes")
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
        Assert.Equal(allowed ? provider.Answer : home ? null : Retry, delivered);
    }

    private static Task<RoleAssignment> AssignRoleAsync(WhatsAppAssistantScenario host, Guid actor, string[] permissions) =>
        host.InTransactionAsync(async sp =>
        {
            var role = "fixture-" + Guid.NewGuid().ToString("N");
            await sp.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            return await sp.GetRequiredService<IUserRepository>().SetRolesAsync(actor, [role], Ct);
        }, Ct);

    private static async Task<string?> RunHomeAsync(WhatsAppAssistantScenario host, string permission, long revision)
    {
        const string turns = "/api/ai/assistant/turns";
        var actor = await host.OperatorAsync(["ai.assistant.use", permission], Ct);
        using var client = host.Client(actor);
        var requestId = Guid.NewGuid();
        var request = new { requestId, question = "¿Qué etiqueta hay?", expectedConnectionRevision = revision };
        using var submitted = await client.PostAsJsonAsync(turns, request, Ct);
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        var next = host.Host.Services.GetRequiredService<ProcessNextAssistantTurn>();
        Assert.True(await next(Ct));
        using var repeated = await client.PostAsJsonAsync(turns, request, Ct);
        Assert.Equal(HttpStatusCode.Accepted, repeated.StatusCode);
        using var response = await client.GetAsync($"{turns}/{requestId}", Ct);
        response.EnsureSuccessStatusCode();
        var turn = await response.ReadJsonAsync();
        Assert.False(await next(Ct));
        Assert.Empty(host.Cloud.Messages);
        if (turn.GetProperty("state").GetString() == "completed") return turn.GetProperty("answer").GetProperty("text").GetString();
        Assert.Equal("failed", turn.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, turn.GetProperty("answer").ValueKind);
        Assert.DoesNotContain(PersonalReadProvider.Marker, turn.GetRawText(), StringComparison.Ordinal);
        Assert.Contains(turn.GetProperty("failure").GetProperty("code").GetString(), new[] { "Ai.Assistant.ToolRejected", "Ai.Assistant.ContentBlocked" });
        return null;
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
