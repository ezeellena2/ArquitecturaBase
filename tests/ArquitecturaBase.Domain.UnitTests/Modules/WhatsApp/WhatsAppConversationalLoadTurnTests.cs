using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Domain.UnitTests.Modules.WhatsApp;

/// <summary>
/// AB-338, E4: what a turn of the load needs of the entities. The load counts the messages it interprets against its own cap (CC-D7);
/// a summary goes in up to six messages, five texts and the buttons (decision of 2026-12-14); after cancelling with words, the same
/// reference is interpreted again with the general catalog, without another row (CC-D6, decision of 2026-12-14).
/// </summary>
public sealed class WhatsAppConversationalLoadTurnTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 15, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_load_counts_its_interpreted_messages_up_to_the_cap()
    {
        var load = WhatsAppConversationalLoad.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, "es", Now, 24);

        Assert.True(load.CountInterpreted(2));
        Assert.True(load.CountInterpreted(2));
        Assert.False(load.CountInterpreted(2));
        Assert.Equal(2, load.InterpretedCount);
    }

    [Fact]
    public void A_finished_load_counts_nothing()
    {
        var load = WhatsAppConversationalLoad.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, "es", Now, 24);
        Assert.True(load.Cancel(null, Now).IsSuccess);

        Assert.False(load.CountInterpreted(20));
        Assert.Equal(0, load.InterpretedCount);
    }

    [Fact]
    public void A_summary_of_a_load_goes_in_up_to_six_messages()
    {
        var first = Automatic();

        var last = WhatsAppAssistantRequest.CreateLoadMessage(first, Guid.CreateVersion7(), 5, Now);

        Assert.Equal(5, last.ActionOrdinal);
        Assert.Equal(first.RequestId, last.OperationRequestId);
        Assert.Equal(first.SourceMessageId, last.SourceMessageId);
        Assert.Throws<ArgumentException>(() => WhatsAppAssistantRequest.CreateLoadMessage(first, Guid.CreateVersion7(), 6, Now));
        Assert.Throws<ArgumentException>(() => WhatsAppAssistantRequest.CreateAction(first, Guid.CreateVersion7(), 3, Now));
    }

    // Review of 2026-12-14: the note of a load cancelled with words takes the message's next free ordinal, and what the same message
    // answers when it is interpreted again goes after it, up to its own cap.
    [Fact]
    public void The_answer_of_a_message_interpreted_again_goes_after_the_ordinals_its_note_took()
    {
        var first = Automatic();

        var note = WhatsAppAssistantRequest.CreateLoadMessage(first, Guid.CreateVersion7(), 1, Now);
        var last = WhatsAppAssistantRequest.CreateLoadMessage(first, Guid.CreateVersion7(), 6, Now, taken: 1);
        var action = WhatsAppAssistantRequest.CreateAction(first, Guid.CreateVersion7(), 3, Now, taken: 1);

        Assert.Equal((1, 6, 3), (note.ActionOrdinal, last.ActionOrdinal, action.ActionOrdinal));
        Assert.Throws<ArgumentException>(() => WhatsAppAssistantRequest.CreateLoadMessage(first, Guid.CreateVersion7(), 1, Now, taken: 1));
        Assert.Throws<ArgumentException>(() => WhatsAppAssistantRequest.CreateLoadMessage(first, Guid.CreateVersion7(), 7, Now, taken: 1));
        Assert.Throws<ArgumentException>(() => WhatsAppAssistantRequest.CreateAction(first, Guid.CreateVersion7(), 4, Now, taken: 1));
    }

    [Fact]
    public void After_cancelling_the_same_reference_is_interpreted_again_with_another_operation_and_context()
    {
        var row = Automatic();
        var cancelled = row.RequestId;
        var next = Guid.CreateVersion7();

        Assert.True(row.Reinterpret(next, "{general-context}", Now));

        Assert.Equal(next, row.RequestId);
        Assert.NotEqual(cancelled, row.RequestId);
        Assert.Equal("{general-context}", row.ContextJson);
        Assert.Equal(WhatsAppAssistantRequestState.Pending, row.State);
        Assert.False(row.Reinterpret(Guid.CreateVersion7(), "{general-context}", Now));
    }

    [Fact]
    public void Only_a_pending_automatic_reference_of_a_message_is_interpreted_again()
    {
        var answered = Automatic();
        Assert.True(answered.FinishWithoutReply(false, Now));
        var manual = WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(),
            Guid.CreateVersion7(), WhatsAppAssistantRequestKind.Manual, 3, 7, "{server-context}", Now, Now.AddHours(1));
        var expired = Automatic();

        Assert.False(answered.Reinterpret(Guid.CreateVersion7(), "{general-context}", Now));
        Assert.False(manual.Reinterpret(Guid.CreateVersion7(), "{general-context}", Now));
        Assert.False(expired.Reinterpret(Guid.CreateVersion7(), "{general-context}", Now.AddHours(1)));
        Assert.False(Automatic().Reinterpret(Guid.CreateVersion7(), " ", Now));
    }

    private static WhatsAppAssistantRequest Automatic() =>
        WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7(),
            Guid.CreateVersion7(), WhatsAppAssistantRequestKind.Automatic, 3, 7, "{load-context}", Now, Now.AddHours(1));

    [Fact]
    public void Back_from_a_person_the_load_counts_its_interpreted_messages_from_the_start()
    {
        var load = WhatsAppConversationalLoad.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 3, "es", Now, 24);
        for (var count = 0; count < 20; count++) Assert.True(load.CountInterpreted(20));
        Assert.False(load.CountInterpreted(20));

        Assert.True(load.Pause());
        Assert.True(load.Resume());

        Assert.Equal(0, load.InterpretedCount);
        Assert.True(load.CountInterpreted(20));
    }
}
