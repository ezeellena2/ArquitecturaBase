using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed partial class WhatsAppAssistantAutomaticTests
{
    [Fact]
    public async Task A_completion_of_an_unknown_reference_is_not_found()
    {
        var host = await HostAsync(withReference: false);
        var transactions = host.UnitOfWork.Transactions;
        host.Assistant.ResetCalls();

        var result = await Service(host).CompleteAsync(host.Context.Contact.Id, host.Request.RequestId, host.Assistant.Outcome, Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(WhatsAppChatErrors.NotFound, result.Error);
        Assert.Equal(transactions, host.UnitOfWork.Transactions);
        Assert.Empty(host.Requests.Rows);
        Assert.Empty(host.Conversation.Outgoing);
        Assert.Empty(host.Assistant.Canceled);
        AssertNoFormOrInterpretation(host);
    }

    [Fact]
    public async Task A_completion_of_another_request_is_an_invalid_proposal()
    {
        var host = await HostAsync();
        var transactions = host.UnitOfWork.Transactions;
        var other = host.Assistant.Outcome.Value with { RequestId = Guid.NewGuid() };
        host.Assistant.ResetCalls();

        var result = await Service(host).CompleteAsync(host.Context.Contact.Id, host.Request.RequestId, other, Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(WhatsAppAssistantErrors.InvalidProposal, result.Error);
        Assert.Equal(transactions, host.UnitOfWork.Transactions);
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal((host.Request.RequestId, WhatsAppAssistantRequestState.Pending), (row.RequestId, row.State));
        Assert.Null(row.ProposalId);
        Assert.Null(row.OutgoingId);
        Assert.Empty(host.Conversation.Outgoing);
        Assert.Empty(host.Assistant.Canceled);
        AssertNoFormOrInterpretation(host);
    }

    [Fact]
    public async Task An_engine_failure_is_answered_before_an_inactive_account_is_checked()
    {
        var host = await HostAsync(withReference: false);
        host.Context.Agents.Agent = host.Agents.Agent = Agent(dailyOffers: 2);
        host.Context.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstQuiet);
        var contact = host.Context.Contact;
        var service = Service(host);
        var work = (await service.PrepareAsync(contact.Id, Ct)).Value!;
        Assert.True(work.ShouldSubmit);
        await host.Context.Users.SetActiveAsync(host.Context.Subject.Id, false, Ct);
        var failed = new AssistantOperationResponse(work.RequestId, "failed", null, null, "Ai.Assistant.ProviderUnavailable");
        host.Assistant.ResetCalls();
        var commits = host.UnitOfWork.Commits;

        var result = await service.CompleteAsync(contact.Id, work.RequestId, failed, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(commits + 1, host.UnitOfWork.Commits);
        var outgoing = Assert.Single(host.Conversation.Outgoing);
        Assert.Equal(WhatsAppOutgoingMessageState.Pending, outgoing.State);
        Assert.Equal(WhatsAppOutgoingMessageKind.Text, outgoing.Kind);
        Assert.Equal("No pude completar la consulta en este momento. Podés volver a intentarlo en este chat.", outgoing.Body);
        Assert.Empty(outgoing.QuickReplies);
        Assert.False(outgoing.IsAssistantHandoff);
        Assert.Equal((WhatsAppConversationMode.Assistant, false), (contact.Mode, contact.NeedsPerson));
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal((WhatsAppAssistantRequestState.Sent, (Guid?)outgoing.Id), (row.State, row.OutgoingId));
        Assert.Equal(row.RequestId, outgoing.RequestId);
        Assert.Empty(host.Assistant.Canceled);
        AssertNoFormOrInterpretation(host);
    }

    [Fact]
    public async Task A_lost_permission_closes_the_request_before_a_newer_message_replaces_it()
    {
        var host = await HostAsync(withReference: false);
        var context = host.Context;
        context.Agents.Agent = host.Agents.Agent = Agent(dailyOffers: 2);
        context.Sources.Add(new FakePersonalReadSource());
        context.Permissions.Permissions[context.Subject.Id] = ["reports.read"];
        context.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstQuiet);
        var previous = Guid.NewGuid();
        host.Reader.ChangeRequest = previous;
        var service = Service(host);
        var work = (await service.PrepareAsync(context.Contact.Id, Ct)).Value!;
        Assert.True(work.ShouldSubmit);
        Assert.Contains(AssistantReadProposal.Reference, work.Operation!.Context.AllowedCapabilities);
        Assert.Equal(previous, work.Operation.PreviousRequestId);
        var answer = host.Assistant.Outcome.Value with
        {
            RequestId = work.RequestId,
            Proposal = new(Guid.NewGuid(), Guid.NewGuid(), AssistantReadProposal.Reference, new AssistantReadProposal(Guid.NewGuid(), 7, []),
                AssistantCapabilityRole.None),
            PersonalAnswer = new("El total es de $ 1.250,50.")
        };
        context.Permissions.Permissions[context.Subject.Id] = [];
        host.Reader.PinnedSource = host.Reader.Source;
        host.Reader.Source = host.Reader.Source! with { Id = Guid.NewGuid(), Body = "Otra consulta" };
        host.Assistant.ResetCalls();
        var commits = host.UnitOfWork.Commits;

        var result = await service.CompleteAsync(context.Contact.Id, work.RequestId, answer, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(commits + 1, host.UnitOfWork.Commits);
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal(WhatsAppAssistantRequestState.Blocked, row.State);
        Assert.Equal(previous, row.PreviousRequestId);
        Assert.Null(row.ChangeRequestId);
        Assert.Null(row.OutgoingId);
        Assert.Empty(host.Conversation.Outgoing);
        Assert.Equal(work.RequestId, Assert.Single(host.Assistant.Canceled).RequestId);
        AssertNoFormOrInterpretation(host);
    }

    private static void AssertNoFormOrInterpretation(WhatsAppAssistantSuggestionFixture host)
    {
        Assert.Null(host.Conversation.Load);
        Assert.Empty(host.Sessions.Rows);
        Assert.Equal((0, 0), (host.Assistant.Gets, host.Assistant.Submits));
    }
}
