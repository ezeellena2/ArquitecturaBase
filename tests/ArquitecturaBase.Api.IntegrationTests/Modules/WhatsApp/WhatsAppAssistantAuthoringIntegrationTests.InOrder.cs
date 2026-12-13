using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// AB-350 with PostgreSQL: a tap on «Crear» of the latest summary is attended before what arrived after it, and creating and saying
// so go together.
public sealed partial class WhatsAppAssistantAuthoringIntegrationTests
{
    private const string LaterText = "Un pedido posterior.";

    [Fact]
    public async Task A_tap_followed_by_a_text_is_attended_first_and_the_text_is_a_new_message()
    {
        var owner = new WhatsAppAuthoringChannelDouble();
        await using var host = await CreateAuthoringHostAsync(owner);
        var (contact, create) = await TapOnSummaryAsync(host);
        await host.AddNewerSourceAsync(contact, Ct);
        Assert.Contains(contact.ContactId, await PendingAsync(host));

        await ProcessTapAsync(host, contact.ContactId);

        Assert.Single(owner.Created);
        await AssertCreatedReplySentAsync(host, contact.ContactId, create);
        var work = await host.ScopeAsync(async services => (await services.GetRequiredService<IWhatsAppAssistantDispatchService>().PrepareAsync(contact.ContactId, Ct)).Value);
        Assert.Equal(LaterText, work!.Operation!.Text);
        Assert.Null(work.Operation.PreviousRequestId);
    }

    [Fact]
    public async Task A_text_that_arrives_while_creating_leaves_the_reply_and_the_mark()
    {
        var owner = new WhatsAppAuthoringChannelDouble();
        await using var host = await CreateAuthoringHostAsync(owner);
        var (contact, create) = await TapOnSummaryAsync(host);
        owner.OnCreate = () => host.AddNewerSourceAsync(contact, Ct);

        await ProcessTapAsync(host, contact.ContactId);

        Assert.Single(owner.Created);
        await AssertCreatedReplySentAsync(host, contact.ContactId, create);
    }

    [Fact]
    public async Task A_repeated_tap_followed_by_a_text_is_answered_twice_with_the_same_proposal()
    {
        var owner = new WhatsAppAuthoringChannelDouble();
        await using var host = await CreateAuthoringHostAsync(owner);
        var (contact, first) = await TapOnSummaryAsync(host);
        var button = await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .Where(message => message.Id == first).Select(message => message.ReplyId!).SingleAsync(Ct));
        var second = await TapAsync(host, contact.ContactId, button);
        await host.AddNewerSourceAsync(contact, Ct);

        await ProcessTapAsync(host, contact.ContactId);
        await ProcessTapAsync(host, contact.ContactId);
        await ProcessTapAsync(host, contact.ContactId);

        Assert.Equal(2, owner.Created.Count);
        Assert.Single(owner.Created.Select(created => (created.RequestId, created.Proposal.Id)).Distinct());
        await AssertCreatedReplySentAsync(host, contact.ContactId, first);
        await AssertCreatedReplySentAsync(host, contact.ContactId, second);
    }

    [Fact]
    public async Task A_restart_between_creating_and_replying_resumes_the_tap_after_a_later_text()
    {
        var owner = new WhatsAppAuthoringChannelDouble();
        await using var host = await CreateAuthoringHostAsync(owner);
        var (contact, create) = await TapOnSummaryAsync(host);
        owner.OnCreate = () => throw new InvalidOperationException("The host stops right after the owner created.");
        await Assert.ThrowsAsync<InvalidOperationException>(() => ProcessTapAsync(host, contact.ContactId));
        owner.OnCreate = null;
        await host.AddNewerSourceAsync(contact, Ct);
        Assert.Contains(contact.ContactId, await PendingAsync(host));

        await ProcessTapAsync(host, contact.ContactId);

        // The owner is asked again for the same proposal, which it creates once, and the person hears it once.
        Assert.Equal(2, owner.Created.Count);
        Assert.Single(owner.Created.Select(created => (created.RequestId, created.Proposal.Id)).Distinct());
        await AssertCreatedReplySentAsync(host, contact.ContactId, create);
    }

    [Fact]
    public async Task An_older_summary_button_followed_by_a_text_answers_that_it_changed()
    {
        var owner = new WhatsAppAuthoringChannelDouble();
        await using var host = await CreateAuthoringHostAsync(owner);
        var contact = await host.ContactAsync(Ct, automatic: true);
        var first = await ReferenceAsync(host, (await SummaryAsync(host, contact.ContactId)).RequestId);
        var old = await OutgoingAsync(host, first.OutgoingId!.Value);
        await host.AddNewerSourceAsync(contact, Ct);
        await SummaryAsync(host, contact.ContactId);
        var stale = await TapAsync(host, contact.ContactId, old.QuickReplies[0].Id);
        await host.AddNewerSourceAsync(contact, Ct);

        await ProcessTapAsync(host, contact.ContactId);

        Assert.Empty(owner.Created);
        Assert.Equal("Esa propuesta ya cambió. Usá los botones de la última.", (await ReplyAsync(host, contact.ContactId, stale)).Body);
    }

    // Out of order it is only attended while its reply can still go out: an old one left behind creates nothing days later.
    [Fact]
    public async Task A_tap_left_behind_by_a_text_for_more_than_a_day_is_not_attended()
    {
        var owner = new WhatsAppAuthoringChannelDouble();
        await using var host = await CreateAuthoringHostAsync(owner);
        var (contact, _) = await TapOnSummaryAsync(host);
        host.Clock.Advance(TimeSpan.FromHours(25));
        await host.AddNewerSourceAsync(contact, Ct);

        await ProcessTapAsync(host, contact.ContactId);

        Assert.Empty(owner.Created);
    }

    private Task<WhatsAppAssistantScenario> CreateAuthoringHostAsync(WhatsAppAuthoringChannelDouble owner) =>
        WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IStructuredAuthoringProposalChannel>(owner))));

    private static async Task<(WhatsAppAssistantContact Contact, Guid Tap)> TapOnSummaryAsync(WhatsAppAssistantScenario host)
    {
        var contact = await host.ContactAsync(Ct, automatic: true);
        var summary = await ReferenceAsync(host, (await SummaryAsync(host, contact.ContactId)).RequestId);
        var buttons = await OutgoingAsync(host, summary.OutgoingId!.Value);
        return (contact, await TapAsync(host, contact.ContactId, buttons.QuickReplies[0].Id));
    }

    private static async Task AssertCreatedReplySentAsync(WhatsAppAssistantScenario host, Guid contactId, Guid tapId)
    {
        var reply = await ReplyAsync(host, contactId, tapId);
        var worker = new WhatsAppOutgoingDriver(host.Host.Services);
        for (var turn = 0; turn < 20 && (await OutgoingAsync(host, reply.Id)).State == WhatsAppOutgoingMessageState.Pending; turn++)
        {
            host.Clock.Advance(TimeSpan.FromSeconds(7));
            if (!await worker.ProcessNextAsync(Ct)) await Task.Delay(TimeSpan.FromMilliseconds(100), TimeProvider.System, Ct);
        }

        var sent = await OutgoingAsync(host, reply.Id);
        Assert.Equal(WhatsAppOutgoingMessageState.Accepted, sent.State);
        Assert.StartsWith("Listo: armé el borrador Lectura de medidores.", sent.Body, StringComparison.Ordinal);
        Assert.NotNull(await host.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppMessage>().AsNoTracking()
            .Where(message => message.Id == tapId).Select(message => message.AssistantProcessedAtUtc).SingleAsync(Ct)));
    }
}
