using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// AB-350 for the support request: «Crear pedido» of the latest proposal is attended before what arrived after it.
public sealed partial class WhatsAppAssistantSupportIntegrationTests
{
    private static readonly Guid CreatedSupportRequestId = Guid.Parse("0193a5c2-0000-7000-8000-000000000350");

    [Fact]
    public async Task A_tap_followed_by_a_text_is_attended_first_and_the_text_is_a_new_message()
    {
        var port = NeutralSupportChannel.Creating(CreatedSupportRequestId, "SOP-350");
        await using var host = await CreateHostAsync(port);
        var (contact, create) = await TapOnProposalAsync(host);
        await host.AddNewerSourceAsync(contact, Ct);

        await ProcessSupportTapAsync(host, contact.ContactId);

        Assert.Single(port.CreatedRequests);
        await AssertSupportReplySentAsync(host, contact.ContactId, create, "Listo: tu pedido es SOP-350.");
        var work = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(contact.ContactId, Ct)).Value);
        Assert.Equal("Un pedido posterior.", work!.Operation!.Text);
        Assert.Null(work.Operation.PreviousRequestId);
    }

    [Fact]
    public async Task A_text_that_arrives_while_creating_leaves_the_reply_and_the_mark()
    {
        var port = NeutralSupportChannel.Creating(CreatedSupportRequestId, "SOP-350");
        await using var host = await CreateHostAsync(port);
        var (contact, create) = await TapOnProposalAsync(host);
        port.OnCreate = () => host.AddNewerSourceAsync(contact, Ct);

        await ProcessSupportTapAsync(host, contact.ContactId);

        Assert.Single(port.CreatedRequests);
        await AssertSupportReplySentAsync(host, contact.ContactId, create, "Listo: tu pedido es SOP-350.");
    }

    [Fact]
    public async Task A_repeated_tap_followed_by_a_text_says_it_was_already_created()
    {
        var port = NeutralSupportChannel.Creating(CreatedSupportRequestId, "SOP-350");
        await using var host = await CreateHostAsync(port);
        var (contact, first) = await TapOnProposalAsync(host);
        var button = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .Where(message => message.Id == first).Select(message => message.ReplyId!).SingleAsync(Ct));
        var second = await TapAsync(host, contact.ContactId, button);
        await host.AddNewerSourceAsync(contact, Ct);

        await ProcessSupportTapAsync(host, contact.ContactId);
        port.NextResult = _ => Result.Failure<SupportRequestCreatedResponse>(SupportRequestChannelErrors.AlreadyCreated(CreatedSupportRequestId, "SOP-350"));
        await ProcessSupportTapAsync(host, contact.ContactId);
        await ProcessSupportTapAsync(host, contact.ContactId);

        Assert.Equal(2, port.CreatedRequests.Count);
        Assert.Single(port.CreatedRequests.Select(request => request.ProposalId).Distinct());
        await AssertSupportReplySentAsync(host, contact.ContactId, first, "Listo: tu pedido es SOP-350.");
        await AssertSupportReplySentAsync(host, contact.ContactId, second, "Ese pedido ya lo creé: es SOP-350.");
    }

    [Fact]
    public async Task A_restart_between_creating_and_replying_resumes_the_tap_after_a_later_text()
    {
        var port = NeutralSupportChannel.Creating(CreatedSupportRequestId, "SOP-350");
        await using var host = await CreateHostAsync(port);
        var (contact, create) = await TapOnProposalAsync(host);
        port.OnCreate = () => throw new InvalidOperationException("The host stops right after the owner created.");
        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessSupportTapAsync(host, contact.ContactId));
        port.OnCreate = null;
        // The real owner finds its request by the proposal and says so instead of creating another.
        port.NextResult = _ => Result.Failure<SupportRequestCreatedResponse>(SupportRequestChannelErrors.AlreadyCreated(CreatedSupportRequestId, "SOP-350"));
        await host.AddNewerSourceAsync(contact, Ct);

        await ProcessSupportTapAsync(host, contact.ContactId);

        Assert.Equal(2, port.CreatedRequests.Count);
        Assert.Single(port.CreatedRequests.Select(request => request.ProposalId).Distinct());
        await AssertSupportReplySentAsync(host, contact.ContactId, create, "Ese pedido ya lo creé: es SOP-350.");
    }

    private static async Task<(WhatsAppAssistantContact Contact, Guid Tap)> TapOnProposalAsync(WhatsAppAssistantScenario host)
    {
        var contact = await host.ContactAsync(Ct, automatic: true);
        var turn = await ProposeAsync(host, contact.ContactId,
            new SupportRequestProposalPayload("problem", "No guarda", "No guarda el borrador.", null));
        var proposal = await OutgoingAsync(host, (await ReferenceAsync(host, turn.RequestId)).OutgoingId!.Value);
        return (contact, await TapAsync(host, contact.ContactId, proposal.QuickReplies[0].Id));
    }

    private static async Task AssertSupportReplySentAsync(WhatsAppAssistantScenario host, Guid contactId, Guid tapId, string start)
    {
        var reply = await TapReplyAsync(host, contactId, tapId);
        host.Clock.Advance(TimeSpan.FromSeconds(7));
        var sent = await DispatchOutgoingAsync(host, reply.Id);
        Assert.Equal(WhatsAppOutgoingMessageState.Accepted, sent.State);
        Assert.StartsWith(start, sent.Body, StringComparison.Ordinal);
        Assert.NotNull(await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .Where(message => message.Id == tapId).Select(message => message.AssistantProcessedAtUtc).SingleAsync(Ct)));
    }
}
