using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Domain.UnitTests.Modules.WhatsApp;

/// <summary>
/// AB-338, E5 (rules 2 and 3): what a revision asks about a file of the chat (which question it goes to, which file to take out, whether
/// to replace one, whether to use what it read, which to take out to make room). The revision fixes it: a tap on its options is read
/// against it, and the next revision, or the end of the load, forgets it.
/// </summary>
public sealed class WhatsAppConversationalLoadFilesTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 18, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Photos = Guid.Parse("0193a5c2-0000-7000-8000-000000000011");
    private static readonly Guid Receipt = Guid.Parse("0193a5c2-0000-7000-8000-000000000012");
    private static readonly Guid Cost = Guid.Parse("0193a5c2-0000-7000-8000-000000000013");
    private static readonly Guid First = Guid.Parse("0193a5c2-0000-7000-8000-000000000021");
    private static readonly Guid Second = Guid.Parse("0193a5c2-0000-7000-8000-000000000022");

    [Fact]
    public void A_revision_keeps_what_it_asked_about_a_file_and_the_next_one_forgets_it()
    {
        var load = Start();
        var asked = new WhatsAppConversationalLoadPending(WhatsAppConversationalLoadPendingKind.Question, Second, [Photos, Receipt]);

        Assert.True(load.Propose(Values(), [new(Photos, 0, First, "photo")], Now, 24, asked).IsSuccess);

        Assert.Equal(2, load.Revision);
        var pending = Assert.IsType<WhatsAppConversationalLoadPending>(load.Pending);
        Assert.Equal((WhatsAppConversationalLoadPendingKind.Question, (Guid?)Second), (pending.Kind, pending.MessageId));
        Assert.Equal([Photos, Receipt], pending.Choices);
        Assert.True(load.Propose(Values(), load.Files, Now.AddMinutes(1), 24).IsSuccess);
        Assert.Null(load.Pending);
    }

    // «¿Lo uso como Costo estimado?»: the values read from the file wait, with the load's content, until the person says yes.
    [Fact]
    public void What_was_read_from_a_file_waits_with_its_question_until_the_person_answers()
    {
        var load = Start();
        var asked = new WhatsAppConversationalLoadPending(WhatsAppConversationalLoadPendingKind.Use, First, [],
            new Dictionary<Guid, string> { [Cost] = "85000" });

        Assert.True(load.Propose(Values(), [new(Receipt, 0, First, "document")], Now, 24, asked).IsSuccess);

        Assert.Equal("85000", load.Pending!.Values![Cost]);
        Assert.Empty(load.Values);
    }

    [Fact]
    public void Pausing_keeps_the_question_and_ending_forgets_it()
    {
        var load = Start();
        Assert.True(load.Propose(Values(), [new(Photos, 0, First, "photo"), new(Photos, 1, Second, "photo")], Now, 24,
            new(WhatsAppConversationalLoadPendingKind.Remove, null, [First, Second])).IsSuccess);

        Assert.True(load.Pause());
        Assert.NotNull(load.Pending);
        Assert.True(load.Resume());
        Assert.True(load.Cancel(null, Now.AddMinutes(1)).IsSuccess);

        Assert.Null(load.Pending);
        Assert.Null(load.PendingJson);
    }

    // The removal of a file whose copy is gone, or another version, is another revision: what was asked about the files is no longer.
    [Fact]
    public void A_file_gone_forgets_the_question()
    {
        var load = Start();
        Assert.True(load.Propose(Values(), [new(Photos, 0, First, "photo")], Now, 24,
            new(WhatsAppConversationalLoadPendingKind.Room, Second, [Photos])).IsSuccess);

        Assert.True(load.RemoveFiles([First], Now.AddMinutes(1), 24).IsSuccess);

        Assert.Null(load.Pending);
    }

    public static TheoryData<WhatsAppConversationalLoadPending> Invalid => new()
    {
        new WhatsAppConversationalLoadPending(WhatsAppConversationalLoadPendingKind.Question, Second, [Photos, Guid.Empty]),
        new WhatsAppConversationalLoadPending(WhatsAppConversationalLoadPendingKind.Question, Second, [Photos, Photos]),
        new WhatsAppConversationalLoadPending(WhatsAppConversationalLoadPendingKind.Question, Guid.Empty, [Photos, Receipt]),
        new WhatsAppConversationalLoadPending(WhatsAppConversationalLoadPendingKind.Remove, null, [.. Enumerable.Range(1, WhatsAppConversationalLoad.MaxFiles + 1).Select(_ => Guid.NewGuid())]),
        new WhatsAppConversationalLoadPending(WhatsAppConversationalLoadPendingKind.Use, First, [], new Dictionary<Guid, string>()),
        new WhatsAppConversationalLoadPending(WhatsAppConversationalLoadPendingKind.Use, First, [], new Dictionary<Guid, string> { [Guid.Empty] = "1" }),
    };

    [Theory]
    [MemberData(nameof(Invalid))]
    public void A_question_that_names_nothing_or_too_much_is_refused(WhatsAppConversationalLoadPending pending)
    {
        var load = Start();

        Assert.Equal(WhatsAppConversationalLoadErrors.InvalidValues, load.Propose(Values(), [], Now, 24, pending).Error);
        Assert.Equal(1, load.Revision);
        Assert.Null(load.Pending);
    }

    [Fact]
    public void A_reading_that_fails_for_a_stored_copy_can_fall_back_to_stored_without_reading()
    {
        var message = WhatsAppMessage.Inbound(Guid.NewGuid(), "wamid.file", WhatsAppMessageKind.ReceivedDocument, null, null, Now);
        Assert.True(message.SetDocumentDescriptor("1234", "application/pdf", new string('a', 64), "factura.pdf"));
        Assert.True(message.StoreDocument("whatsapp/documents/" + message.Id.ToString("N") + ".pdf", 120, new string('b', 64), 1, null).IsSuccess);
        Assert.True(message.RequestDocumentReading(Guid.NewGuid(), "{}", 1, Now.AddDays(1), Now).IsSuccess);

        message.KeepDocumentStoredWithoutReading("quota");

        Assert.Equal((WhatsAppDocumentState.Stored, (string?)null, "quota"),
            (message.DocumentState, message.DocumentReadingJson, message.DocumentFailureCode));
    }

    private static WhatsAppConversationalLoad Start() =>
        WhatsAppConversationalLoad.Start(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 1, "es", Now.AddMinutes(-5), 24);

    private static Dictionary<string, string> Values() => new(StringComparer.Ordinal);
}
