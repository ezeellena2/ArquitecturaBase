using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppAssistantQueryRecoveryTests(ApiFactory factory)
{
    private const string PersonalAnswer = "El total de hoy es 42.";
    private const string Retry = "No pude completar la consulta en este momento. Podés volver a intentarlo en este chat.";
    private const string Handoff = "Te paso con una persona del equipo.";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("missing", false)]
    [InlineData("personal", false)]
    [InlineData("form", false)]
    [InlineData("missing", true)]
    [InlineData("form", true)]
    public async Task Turning_off_drafting_recovers_only_the_original_operation_and_keeps_an_accepted_form(string result, bool duringGet)
    {
        var owner = new WhatsAppPersonalReadProbe();
        await using var host = await CreateAsync(owner);
        var (person, work) = await PrepareAsync(host);
        var original = await RequestAsync(host, person.ContactId);
        Assert.Equal(WhatsAppAssistantRequestState.Pending, original.State);
        var operation = work.Operation!;
        if (result != "missing")
            Assert.True((await host.Operations.SubmitAsync(operation, Ct)).IsSuccess);
        if (result == "form") host.Outcome(person, work, "ready");
        if (result == "personal") host.Operations.Complete(Answer(operation, owner));
        var lookups = owner.SourceLookups;
        if (duringGet)
        {
            // The lookup cannot return until another scope has committed the change.
            host.Operations.BeforeGetReturnsAsync = async id =>
            {
                Assert.Equal(work.RequestId, id);
                host.Operations.BeforeGetReturnsAsync = null;
                await SetDraftingAsync(host, false);
                lookups = owner.SourceLookups;
            };
        }
        else await SetDraftingAsync(host, false);

        var processor = host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>();
        await processor.RunContactAsync(person.ContactId, Ct);
        await processor.RunContactAsync(person.ContactId, Ct);

        Assert.Equal(result == "missing" ? ["Get"] : new[] { "Submit", "Get" }, host.Operations.Calls);
        Assert.Equal(work.RequestId, Assert.Single(host.Operations.ReadRequestIds));
        Assert.Equal(operation.Context.AllowedCapabilities, Assert.Single(host.Operations.ReadContexts).AllowedCapabilities);
        Assert.Equal(lookups, owner.SourceLookups);
        Assert.Equal(0, owner.Executions);
        var closed = await RequestAsync(host, person.ContactId);
        Assert.Equal((original.Id, work.RequestId, original.ContextJson), (closed.Id, closed.RequestId, closed.ContextJson));
        Assert.Equal(WhatsAppAssistantRequestState.Sent, closed.State);
        var outgoing = await OutgoingAsync(host, person.ContactId);
        Assert.Equal(closed.OutgoingId, outgoing.Id);
        Assert.NotEqual(PersonalAnswer, outgoing.Body);
        if (result == "form") Assert.Equal(WhatsAppOutgoingMessageKind.Flow, outgoing.Kind);
        else Assert.Equal(result == "personal" ? Handoff : Retry, outgoing.Body);
        Assert.Equal(result == "form" ? 1 : 0, await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>()
            .Set<WhatsAppFlowSession>().CountAsync(row => row.ContactId == person.ContactId, Ct)));
        var driver = new WhatsAppOutgoingDriver(host.Host.Services);
        await driver.ProcessContactAsync(person.ContactId, Ct);
        await driver.ProcessContactAsync(person.ContactId, Ct);
        Assert.Single(host.Cloud.Messages);
        Assert.Equal(WhatsAppOutgoingMessageState.Accepted, (await OutgoingAsync(host, person.ContactId)).State);
    }

    [Fact]
    public async Task A_request_closed_during_lookup_is_not_submitted_even_if_drafting_is_still_enabled()
    {
        var owner = new WhatsAppPersonalReadProbe();
        await using var host = await CreateAsync(owner);
        var (person, work) = await PrepareAsync(host);
        host.Operations.BeforeGetReturnsAsync = id =>
            host.CompleteOutcomeAsync(person.ContactId, new(id, "failed", null, null, null), Ct);

        var processor = host.Host.Services.GetRequiredService<WhatsAppInboundProcessor>();
        await processor.RunContactAsync(person.ContactId, Ct);
        await processor.RunContactAsync(person.ContactId, Ct);

        Assert.Equal(["Get"], host.Operations.Calls);
        Assert.Equal(work.RequestId, Assert.Single(host.Operations.ReadRequestIds));
        Assert.Equal(WhatsAppAssistantRequestState.Sent, (await RequestAsync(host, person.ContactId)).State);
        Assert.Equal(Retry, (await OutgoingAsync(host, person.ContactId)).Body);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task Withdrawal_after_queueing_stops_a_personal_answer_even_after_reservation(bool reserveFirst, bool revokePermission)
    {
        var owner = new WhatsAppPersonalReadProbe();
        await using var host = await CreateAsync(owner);
        var (person, work) = await PrepareAsync(host);
        var contactId = person.ContactId;
        await host.CompleteOutcomeAsync(contactId, Answer(work.Operation!, owner), Ct);
        var queued = await OutgoingAsync(host, contactId);
        Assert.Equal((WhatsAppOutgoingMessageState.Pending, PersonalAnswer), (queued.State, queued.Body));
        Task WithdrawAsync() => revokePermission
            ? host.InTransactionAsync(services => services.GetRequiredService<IUserRepository>().SetRolesAsync(person.RecipientId, [], Ct), Ct)
            : SetDraftingAsync(host, false);
        if (reserveFirst)
        {
            var reserved = await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppChatDispatchService>().ReserveAsync(contactId, Ct));
            var operation = Assert.IsType<WhatsAppDispatchResponse>(reserved.Value.Operation);
            Assert.Equal(queued.Id, operation.Id);
            await WithdrawAsync();
            var started = await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppChatDispatchService>()
                .MarkAssistantMessageEffectAsync(contactId, operation.Id, operation.DispatchReservationId!.Value, Ct));
            Assert.True(started.IsSuccess);
            Assert.False(started.Value);
        }
        else
        {
            await WithdrawAsync();
            await new WhatsAppOutgoingDriver(host.Host.Services).ProcessContactAsync(contactId, Ct);
        }
        var rejected = await OutgoingAsync(host, contactId);
        Assert.Equal((queued.Id, WhatsAppOutgoingMessageState.Failed, WhatsAppAssistantErrors.Forbidden.Code),
            (rejected.Id, rejected.State, rejected.FailureCode));
        Assert.Null(rejected.MessageEffectStartedAtUtc);
        Assert.Empty(host.Cloud.Messages);
    }

    private Task<WhatsAppAssistantScenario> CreateAsync(WhatsAppPersonalReadProbe owner) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            foreach (var service in services.Where(item => item.ServiceType == typeof(IAssistantCapabilitySource)
                && item.ImplementationType?.IsAssignableTo(typeof(IAssistantPersonalReadSource)) == true).ToArray())
                services.Remove(service);
            services.AddSingleton<IAssistantCapabilitySource>(owner);
        }));

    private static async Task<(WhatsAppAssistantContact, WhatsAppAssistantWorkResponse)> PrepareAsync(WhatsAppAssistantScenario host)
    {
        await SetDraftingAsync(host, true);
        host.Operations.AllowSubmit = true;
        var person = await host.ContactAsync(Ct, automatic: true);
        host.Clock.Advance(WhatsAppAssistantAgentLimits.BurstQuiet);
        var prepared = await host.ScopeAsync(services => services.GetRequiredService<IWhatsAppAssistantDispatchService>()
            .PrepareAsync(person.ContactId, Ct));
        var work = Assert.IsType<WhatsAppAssistantWorkResponse>(prepared.Value);
        Assert.Contains(AssistantReadProposal.Reference, work.Operation!.Context.AllowedCapabilities);
        return (person, work);
    }

    private static Task SetDraftingAsync(WhatsAppAssistantScenario host, bool enabled) => host.ScopeAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var agent = await db.Set<WhatsAppAssistantAgent>().SingleOrDefaultAsync(Ct) ?? WhatsAppAssistantAgent.Create("es");
        var limits = WhatsAppAssistantAgentLimits.DefaultLimits;
        if (!enabled) limits = limits with { AllowedActions = [.. limits.AllowedActions.Except([WhatsAppAssistantActionKind.DraftedReply])] };
        Assert.True(agent.Update(new("Asistente", "", "", "", "", new(Handoff, null)), [], limits).IsSuccess);
        if (db.Entry(agent).State == EntityState.Detached) db.Add(agent);
        await db.SaveChangesAsync(Ct);
    });

    private static AssistantOperationResponse Answer(AssistantOperationRequest operation, WhatsAppPersonalReadProbe owner) =>
        new(operation.RequestId, "completed", new(Guid.NewGuid(), Guid.NewGuid(), AssistantReadProposal.Reference, owner.Receipt, AssistantCapabilityRole.None),
            new("fixture", 1, "fixture", 1, operation.OccurredAtUtc, operation.Context.ChannelId), null) { PersonalAnswer = new(PersonalAnswer) };

    private static Task<WhatsAppAssistantRequest> RequestAsync(WhatsAppAssistantScenario host, Guid contactId) =>
        host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppAssistantRequest>()
            .AsNoTracking().SingleAsync(row => row.ContactId == contactId, Ct));

    private static Task<WhatsAppOutgoingMessage> OutgoingAsync(WhatsAppAssistantScenario host, Guid contactId) =>
        host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppOutgoingMessage>()
            .AsNoTracking().SingleAsync(row => row.ContactId == contactId, Ct));
}
