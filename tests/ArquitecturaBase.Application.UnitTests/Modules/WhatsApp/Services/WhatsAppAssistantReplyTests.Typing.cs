using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// AB-437: «escribiendo…» on the person's message while the assistant prepares the answer. The dispatch asks for it only when it starts
/// a turn the saved agent answers (Asistente, a linked account and the 24-hour window open), never for Atención manual nor again for a
/// turn that only waits for the engine.
/// </summary>
public sealed partial class WhatsAppAssistantReplyTests
{
    private const string TypingWaMessageId = "wamid.fictitious-typing";

    [Fact]
    public async Task A_new_turn_of_the_saved_agent_asks_to_show_typing_on_the_persons_message()
    {
        var arranged = await TypingAsync();

        var work = await arranged.Dispatch.PrepareAsync(arranged.Host.Context.Contact.Id, Ct);

        Assert.True(work.Value!.ShouldSubmit);
        Assert.Equal(TypingWaMessageId, work.Value.TypingMessageId);
    }

    [Fact]
    public async Task Without_a_saved_agent_the_turn_goes_on_without_typing()
    {
        var arranged = await TypingAsync();
        arranged.Agents.Agent = null;
        arranged.Host.Context.Agents.Agent = null;

        var work = await arranged.Dispatch.PrepareAsync(arranged.Host.Context.Contact.Id, Ct);

        Assert.NotNull(work.Value);
        Assert.Null(work.Value.TypingMessageId);
    }

    [Fact]
    public async Task A_turn_that_still_waits_for_the_engine_does_not_ask_for_typing_again()
    {
        var arranged = await TypingAsync();
        var contactId = arranged.Host.Context.Contact.Id;
        var first = await arranged.Dispatch.PrepareAsync(contactId, Ct);

        var again = await arranged.Dispatch.PrepareAsync(contactId, Ct);

        Assert.Equal(first.Value!.RequestId, again.Value!.RequestId);
        Assert.Null(again.Value.TypingMessageId);
    }

    [Fact]
    public async Task Past_the_24_hour_window_no_turn_starts_and_nothing_shows_typing()
    {
        var arranged = await TypingAsync();
        arranged.Host.Context.Clock.Advance(TimeSpan.FromHours(24));

        var work = await arranged.Dispatch.PrepareAsync(arranged.Host.Context.Contact.Id, Ct);

        Assert.Null(work.Value);
        Assert.Empty(arranged.Host.Requests.Rows);
    }

    [Fact]
    public async Task In_atencion_manual_the_operators_suggestion_never_shows_typing_to_the_person()
    {
        var arranged = await TypingAsync();
        var host = arranged.Host;
        host.Context.Contact.ChangeMode(WhatsAppConversationMode.Manual, host.Context.Operator.Id, host.Context.Clock.GetUtcNow().UtcDateTime);
        Assert.True((await host.Service.RequestAsync(host.Request with { RequestId = Guid.NewGuid(), ExpectedModeRevision = host.Context.Contact.ModeRevision }, Ct)).IsSuccess);

        var work = await arranged.Dispatch.PrepareAsync(host.Context.Contact.Id, Ct);

        Assert.Equal(WhatsAppAssistantRequestKind.Manual, Assert.Single(host.Requests.Rows).Kind);
        Assert.Null(work.Value?.TypingMessageId);
    }

    // A message of the person with its wamid, a saved agent in the turn's context and the person stopped writing.
    private static async Task<Arranged> TypingAsync()
    {
        var arranged = await BuildAsync();
        var host = arranged.Host;
        host.Reader.Source = host.Reader.Source! with { WaMessageId = TypingWaMessageId };
        host.Context.Agents.Agent = Agent();
        host.Context.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstQuiet);
        return arranged;
    }
}
