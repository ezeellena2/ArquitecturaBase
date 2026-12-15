using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

// AB-338, E5 (rules 2 and 3, tables CC2 and CC3): the fixed texts of the files of a load. A question of files shows in the summary counted
// and named (a photo by its time in the business's zone, a document by its name) and the closing question counts the attachments apart;
// what a file did and what is asked about it (which question, replace, which to take out, whether to use what it says) go with options
// whose titles fit a button or a list's row.
public sealed class WhatsAppConversationalLoadFileTextTests
{
    private const string Zone = "America/Argentina/Buenos_Aires";
    private static readonly DateTime At1022 = new(2026, 12, 14, 13, 22, 0, DateTimeKind.Utc);
    private static readonly DateTime At1034 = new(2026, 12, 14, 13, 34, 0, DateTimeKind.Utc);

    [Fact]
    public void A_question_of_files_is_counted_and_named_by_time_or_by_name()
    {
        static WhatsAppConversationalLoadGoneFile Photo(DateTime at) => new(Guid.NewGuid(), true, "image.jpg", at);
        static WhatsAppConversationalLoadGoneFile Document(string name) => new(Guid.NewGuid(), false, name, At1022);

        Assert.Null(WhatsAppConversationalLoadTextPolicy.Files([], "es", Zone));
        Assert.Equal("1 (la de las 10:22)", WhatsAppConversationalLoadTextPolicy.Files([Photo(At1022)], "es", Zone));
        Assert.Equal("2 (las de las 10:22 y 10:34)", WhatsAppConversationalLoadTextPolicy.Files([Photo(At1022), Photo(At1034)], "es", Zone));
        Assert.Equal("presupuesto-persiana.pdf", WhatsAppConversationalLoadTextPolicy.Files([Document("presupuesto-persiana.pdf")], "es", Zone));
        Assert.Equal("2 (la foto de las 10:34 y factura.pdf)", WhatsAppConversationalLoadTextPolicy.Files([Photo(At1034), Document("factura.pdf")], "es", Zone));
        Assert.Equal("2 (the ones from 10:22 and 10:34)", WhatsAppConversationalLoadTextPolicy.Files([Photo(At1022), Photo(At1034)], "en", Zone));
    }

    [Fact]
    public void The_closing_question_of_a_long_summary_counts_the_attachments_apart_from_the_answers()
    {
        WhatsAppConversationalLoadLine[] lines =
        [
            new("Qué pasó", new string('x', 1100)),
            new("Lugar", "Depósito"),
            new("Fotos", "2 (las de las 10:22 y 10:34)", Files: 2),
            new("Comprobante", null, Files: 0),
        ];

        var messages = WhatsAppConversationalLoadTextPolicy.Summary("Reporte de incidencia", null, lines, "es");

        Assert.Equal("¿Guardo *Reporte de incidencia* con estos 2 datos y 2 adjuntos?", messages[^1].Body);
        Assert.Equal("¿Guardo *Reporte de incidencia* con este dato y 1 adjunto?", WhatsAppConversationalLoadTextPolicy.Summary("Reporte de incidencia", null,
            [new("Qué pasó", new string('x', 1100)), new("Fotos", "1 (la de las 10:22)", Files: 1)], "es")[^1].Body);
    }

    [Fact]
    public void A_file_attached_says_where_it_went_and_how_many_photos_there_are()
    {
        var photos = new WhatsAppConversationalLoadFileQuestion(Guid.NewGuid(), "photo", "Fotos", 0, 3);
        var receipt = new WhatsAppConversationalLoadFileQuestion(Guid.NewGuid(), "document", "Comprobante", 0, 1);

        Assert.Equal("Sumé la foto a *Fotos* (1 de 3).", WhatsAppConversationalLoadTextPolicy.Attached(photos, true, 1, "es"));
        Assert.Equal("Lo adjunto en *Comprobante*.", WhatsAppConversationalLoadTextPolicy.Attached(receipt, false, 1, "es"));
        Assert.Equal("Sumé la foto a *Comprobante*.", WhatsAppConversationalLoadTextPolicy.Attached(receipt, true, 1, "es"));
    }

    [Fact]
    public void Replacing_taking_out_and_using_what_a_file_says_are_asked_with_their_options()
    {
        var replace = Assert.Single(WhatsAppConversationalLoadTextPolicy.AskReplace(null, "Comprobante", "presupuesto-persiana.pdf",
            "factura-0001-00012345.pdf", "es"));
        var remove = Assert.Single(WhatsAppConversationalLoadTextPolicy.AskRemove(null, "Fotos", true, ["La de las 10:22", "La de las 10:34"], "es"));
        var use = Assert.Single(WhatsAppConversationalLoadTextPolicy.AskUse("Lo adjunto en *Comprobante*.", [("Costo estimado", "$ 85.000,00")], "es"));

        Assert.Equal("*Comprobante* ya tiene presupuesto-persiana.pdf. ¿Lo reemplazo por factura-0001-00012345.pdf?", replace.Body);
        Assert.Equal(["Reemplazar", "Dejar el anterior"], replace.Buttons);
        Assert.Equal("¿Cuál foto saco de *Fotos*?", remove.Body);
        Assert.Equal(["La de las 10:22", "La de las 10:34"], remove.Buttons);
        Assert.Equal("Lo adjunto en *Comprobante*.\n\nEl archivo trae *$ 85.000,00*. ¿Lo uso como *Costo estimado*?", use.Body);
        Assert.Equal(["Sí, usarlo", "No"], use.Buttons);
    }

    [Fact]
    public void Several_values_of_a_file_are_asked_together_one_per_line()
    {
        var use = Assert.Single(WhatsAppConversationalLoadTextPolicy.AskUse(null, [("Costo estimado", "85.000"), ("Cuándo pasó", "12/12/2026")], "es"));

        Assert.Equal("El archivo trae estos datos:\n*Costo estimado:* 85.000\n*Cuándo pasó:* 12/12/2026\n¿Los uso?", use.Body);
        Assert.Equal(["Sí, usarlos", "No"], use.Buttons);
    }

    // A full question of photos gives its photos and «No la sumo»: four options go as a list.
    [Fact]
    public void Making_room_lists_the_files_held_and_not_adding_it_last()
    {
        var room = Assert.Single(WhatsAppConversationalLoadTextPolicy.AskRoom(null, "Fotos", ["La de las 10:22", "La de las 10:34", "La de las 10:40"], "es"));

        Assert.Equal("*Fotos* ya tiene 3. Decime cuál saco o no la sumo.", room.Body);
        Assert.Equal(["La de las 10:22", "La de las 10:34", "La de las 10:40", "No la sumo"], room.Rows);
        Assert.Equal("Elegir", room.ListButton);
    }

    [Fact]
    public void Titles_that_do_not_fit_are_cut_and_numbered_when_two_would_read_the_same()
    {
        Assert.Equal(["Fotos", "Comprobante"], WhatsAppConversationalLoadTextPolicy.Titles(["Fotos", "Comprobante"]));
        Assert.Equal(["Foto del frente del loc…", "Fotos"],
            WhatsAppConversationalLoadTextPolicy.Titles(["Foto del frente del local en la calle", "Fotos"]));
        Assert.Equal(["1. presupuesto-persiana…", "2. presupuesto-persiana…"],
            WhatsAppConversationalLoadTextPolicy.Titles(["presupuesto-persiana-de-enero-a.pdf", "presupuesto-persiana-de-enero-b.pdf"]));
        // Case-insensitive duplicates within 3 options and 20 chars are numbered so Meta never rejects identical button titles.
        Assert.Equal(["1. La de las 10:22", "2. La de las 10:22"],
            WhatsAppConversationalLoadTextPolicy.Titles(["La de las 10:22", "La de las 10:22"]));
        Assert.Equal(["1. factura.pdf", "2. Factura.pdf"],
            WhatsAppConversationalLoadTextPolicy.Titles(["factura.pdf", "Factura.pdf"]));
        // Truncation respects grapheme boundaries so UTF-16 surrogate pairs are never split in half.
        var withEmoji = "1234567890123456789012\U0001F4F7ab";
        var cut = Assert.Single(WhatsAppConversationalLoadTextPolicy.Titles(["a", "b", "c", withEmoji]).Skip(3));
        Assert.True(cut.Length <= WhatsAppConversationalLoadTextPolicy.RowTitleMax);
        Assert.True(WhatsAppOutgoingMessage.IsVisibleBody(cut));
    }

    [Fact]
    public void Escaped_file_names_with_underscores_are_accepted_by_outgoing_assistant_messages_and_gone_notices()
    {
        var summary = Assert.Single(WhatsAppConversationalLoadTextPolicy.Summary("Reporte de incidencia", null,
            [new("Comprobante", "factura_01.pdf", Files: 1)], "es"));
        var ask = Assert.Single(WhatsAppConversationalLoadTextPolicy.AskQuestion(null, false, "factura_01.pdf", ["Comprobante", "Anexo"], "es"));
        var gone = WhatsAppConversationalLoadReplyPolicy.FilesGone([new(Guid.NewGuid(), false, "factura_01.pdf", At1022)], "es", Zone);
        var userId = Guid.NewGuid();
        var contactId = Guid.NewGuid();

        var summaryOutgoing = WhatsAppOutgoingMessage.CreateAssistantQuickReplies(userId, contactId, Guid.NewGuid(), summary.Body,
            [.. summary.Buttons!.Select((title, index) => new WhatsAppOutgoingQuickReply($"FORM_CONVERSATION:1:{index}", title, 0))],
            At1022, 1, "5491122334455", 1);
        var askOutgoing = WhatsAppOutgoingMessage.CreateAssistantQuickReplies(userId, contactId, Guid.NewGuid(), ask.Body,
            [.. ask.Buttons!.Select((title, index) => new WhatsAppOutgoingQuickReply($"FORM_LOAD_ANSWER:1:{index}", title, 0))],
            At1022, 1, "5491122334455", 1);
        var goneOutgoing = WhatsAppOutgoingMessage.CreateAssistantText(userId, contactId, Guid.NewGuid(), gone, At1022, 1, "5491122334455", 1);

        Assert.Contains("factura\u200C_\u200C01.pdf", summaryOutgoing.Body, StringComparison.Ordinal);
        Assert.Contains("factura\u200C_\u200C01.pdf", askOutgoing.Body, StringComparison.Ordinal);
        Assert.Contains("factura\u200C_\u200C01.pdf", goneOutgoing.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void Asking_whether_to_use_a_single_long_value_splits_the_text_and_keeps_the_button_message_within_limit()
    {
        var longText = new string('a', 1400);
        var messages = WhatsAppConversationalLoadTextPolicy.AskUse("Lo adjunto en *Comprobante*.", [("Observaciones", longText)], "es");

        Assert.Equal(2, messages.Count);
        Assert.Null(messages[0].Buttons);
        Assert.Equal("¿Lo uso como *Observaciones*?", messages[1].Body);
        Assert.Equal(["Sí, usarlo", "No"], messages[1].Buttons);
        var outgoing = WhatsAppOutgoingMessage.CreateAssistantQuickReplies(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), messages[1].Body,
            [.. messages[1].Buttons!.Select((title, index) => new WhatsAppOutgoingQuickReply($"FORM_LOAD_ANSWER:1:{index}", title, 0))],
            At1022, 1, "5491122334455", 1);
        Assert.Equal(WhatsAppOutgoingMessageKind.QuickReplies, outgoing.Kind);
    }

    [Fact]
    public void A_question_of_files_with_a_minimum_asks_for_at_least_that_many()
    {
        var asked = Assert.Single(WhatsAppConversationalLoadTextPolicy.Missing(null, ["Fotos"],
            new WhatsAppConversationalLoadAsk("Fotos", WhatsAppConversationalLoadAskKind.File, MinFiles: 2), "es"));

        Assert.Equal("Falta *Fotos*.\n\nMandame *Fotos* por acá: hacen falta al menos 2.", asked.Body);
    }
}
