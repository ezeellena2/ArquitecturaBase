using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

// AB-338, E5 (tables CC2, CC3 and CC5): what a file of the chat does to a load, and what a tap on what the revision asked about it does.
// Sumar una foto, quitar un adjunto (by its time, asking which when it can be more than one), reemplazar el PDF, the question it goes
// in when there are two, a full question that makes room, a file no question takes, and an old tap.
public sealed class WhatsAppConversationalLoadFileStepTests
{
    private const string Zone = "America/Argentina/Buenos_Aires";
    private const string Form = "Reporte de incidencia";
    private static readonly Guid Photos = Guid.Parse("0193a5c2-0000-7000-8000-000000000301");
    private static readonly Guid Receipt = Guid.Parse("0193a5c2-0000-7000-8000-000000000302");
    private static readonly Guid Ticket = Guid.Parse("0193a5c2-0000-7000-8000-000000000303");
    private static readonly WhatsAppConversationalLoadFileQuestion PhotosQuestion = new(Photos, "photo", "Fotos", 0, 3);
    private static readonly WhatsAppConversationalLoadFileQuestion ReceiptQuestion = new(Receipt, "document", "Comprobante", 0, 1);
    private static readonly WhatsAppConversationalLoadFileQuestion TicketQuestion = new(Ticket, "photo", "Foto del ticket", 0, 1);

    private static readonly WhatsAppConversationalLoadGoneFile At1022 = Photo(13, 22);
    private static readonly WhatsAppConversationalLoadGoneFile At1034 = Photo(13, 34);
    private static readonly WhatsAppConversationalLoadGoneFile At1040 = Photo(13, 40);
    private static readonly WhatsAppConversationalLoadGoneFile Budget = new(Guid.NewGuid(), false, "presupuesto-persiana.pdf", new(2026, 12, 14, 14, 0, 0, DateTimeKind.Utc));
    private static readonly WhatsAppConversationalLoadGoneFile Invoice = new(Guid.NewGuid(), false, "factura-0001-00012345.pdf", new(2026, 12, 14, 14, 40, 0, DateTimeKind.Utc));

    [Fact]
    public void A_photo_is_added_to_its_question_without_reading_it_and_says_how_many_there_are()
    {
        var step = Arrive(At1034, [PhotosQuestion, ReceiptQuestion], [new(Photos, 0, At1022.MessageId, "photo")]);

        Assert.Equal("Sumé la foto a *Fotos* (2 de 3).", step.Lead);
        Assert.Equal([new(Photos, 0, At1022.MessageId, "photo"), new(Photos, 1, At1034.MessageId, "photo")], step.Files);
        Assert.Null(step.Pending);
        Assert.Null(step.Question);
    }

    [Fact]
    public void A_second_pdf_for_a_question_that_takes_one_asks_to_replace_it_and_the_tap_replaces_or_keeps()
    {
        IReadOnlyList<WhatsAppConversationalLoadFile> files = [new(Receipt, 0, Budget.MessageId, "document")];

        var asked = Arrive(Invoice, [PhotosQuestion, ReceiptQuestion], files);
        var replaced = Answer(asked.Pending!, 0, "Reemplazar", [PhotosQuestion, ReceiptQuestion], files);
        var kept = Answer(asked.Pending!, 1, "Dejar el anterior", [PhotosQuestion, ReceiptQuestion], files);

        Assert.Equal("*Comprobante* ya tiene presupuesto-persiana.pdf. ¿Lo reemplazo por factura-0001-00012345.pdf?", Assert.Single(asked.Question!).Body);
        Assert.Equal((WhatsAppConversationalLoadPendingKind.Replace, (Guid?)Invoice.MessageId), (asked.Pending!.Kind, asked.Pending.MessageId));
        Assert.Equal("Listo, lo reemplacé.", replaced!.Lead);
        Assert.Equal([new(Receipt, 0, Invoice.MessageId, "document")], replaced.Files);
        Assert.Equal("Listo, dejé el anterior.", kept!.Lead);
        Assert.Equal(files, kept.Files);
    }

    [Fact]
    public void With_two_questions_of_photos_it_asks_which_and_the_tap_adds_it_there()
    {
        var asked = Arrive(At1022, [PhotosQuestion, TicketQuestion], []);
        var added = Answer(asked.Pending!, 1, "Foto del ticket", [PhotosQuestion, TicketQuestion], []);

        var question = Assert.Single(asked.Question!);
        Assert.Equal("¿En qué pregunta va la foto?", question.Body);
        Assert.Equal(["Fotos", "Foto del ticket"], question.Buttons);
        Assert.Equal("Sumé la foto a *Foto del ticket*.", added!.Lead);
        Assert.Equal([new(Ticket, 0, At1022.MessageId, "photo")], added.Files);
    }

    [Fact]
    public void A_full_question_of_photos_asks_which_to_take_out_and_the_tap_makes_room_or_does_not_add_it()
    {
        var newer = Photo(13, 50);
        IReadOnlyList<WhatsAppConversationalLoadFile> files =
            [new(Photos, 0, At1022.MessageId, "photo"), new(Photos, 1, At1034.MessageId, "photo"), new(Photos, 2, At1040.MessageId, "photo")];

        var asked = Arrive(newer, [PhotosQuestion], files);
        var room = Answer(asked.Pending!, 0, "La de las 10:22", [PhotosQuestion], files, newer);
        var none = Answer(asked.Pending!, 3, "No la sumo", [PhotosQuestion], files, newer);

        var question = Assert.Single(asked.Question!);
        Assert.Equal("*Fotos* ya tiene 3. Decime cuál saco o no la sumo.", question.Body);
        Assert.Equal(["La de las 10:22", "La de las 10:34", "La de las 10:40", "No la sumo"], question.Rows);
        Assert.Equal("Saqué la foto de las 10:22. Sumé la foto a *Fotos* (3 de 3).", room!.Lead);
        Assert.Equal([At1034.MessageId, At1040.MessageId, newer.MessageId], room.Files.OrderBy(file => file.Position).Select(file => file.MessageId));
        Assert.Equal("Listo, no la sumé.", none!.Lead);
        Assert.Equal(files, none.Files);
    }

    [Fact]
    public void Taking_out_a_photo_by_its_time_takes_it_and_without_saying_which_of_two_it_asks()
    {
        IReadOnlyList<WhatsAppConversationalLoadFile> files = [new(Photos, 0, At1022.MessageId, "photo"), new(Photos, 1, At1034.MessageId, "photo")];

        var named = WhatsAppConversationalLoadFileStepPolicy.Remove("la de las 10:34", Form, [PhotosQuestion], files, Described(), "es", Zone);
        var asked = WhatsAppConversationalLoadFileStepPolicy.Remove(null, Form, [PhotosQuestion], files, Described(), "es", Zone);
        var tapped = Answer(asked.Pending!, 1, "La de las 10:34", [PhotosQuestion], files);

        Assert.Equal("Saqué la foto de las 10:34.", named.Lead);
        Assert.Equal([new(Photos, 0, At1022.MessageId, "photo")], named.Files);
        var question = Assert.Single(asked.Question!);
        Assert.Equal("¿Cuál foto saco de *Fotos*?", question.Body);
        Assert.Equal(["La de las 10:22", "La de las 10:34"], question.Buttons);
        Assert.Equal(named.Files, tapped!.Files);
    }

    [Fact]
    public void A_single_file_goes_when_none_is_named_and_words_that_fit_none_ask_among_all()
    {
        IReadOnlyList<WhatsAppConversationalLoadFile> files = [new(Receipt, 0, Budget.MessageId, "document")];

        Assert.Empty(WhatsAppConversationalLoadFileStepPolicy.Remove(null, Form, [ReceiptQuestion], files, Described(), "es", Zone).Files);
        var asked = WhatsAppConversationalLoadFileStepPolicy.Remove("el remito", Form, [ReceiptQuestion], files, Described(), "es", Zone);
        Assert.Equal(files, asked.Files);
        Assert.Equal("¿Cuál saco de *Comprobante*?", Assert.Single(asked.Question!).Body);
        Assert.Equal("Saqué presupuesto-persiana.pdf.",
            WhatsAppConversationalLoadFileStepPolicy.Remove("presupuesto", Form, [ReceiptQuestion], files, Described(), "es", Zone).Lead);
        var underscored = new WhatsAppConversationalLoadGoneFile(Guid.NewGuid(), false, "factura_01.pdf", new(2026, 12, 14, 14, 10, 0, DateTimeKind.Utc));
        Assert.Equal("Saqué factura\u200C_\u200C01.pdf.",
            WhatsAppConversationalLoadFileStepPolicy.Remove("factura", Form, [ReceiptQuestion], [new(Receipt, 0, underscored.MessageId, "document")],
                Described(underscored), "es", Zone).Lead);
    }

    [Fact]
    public void Taking_out_a_morning_photo_matches_its_time_without_a_leading_zero_and_not_nineteen_hours()
    {
        var at0905 = Photo(12, 5); // 09:05 in America/Argentina/Buenos_Aires (UTC-3)
        var at1905 = Photo(22, 5); // 19:05 in America/Argentina/Buenos_Aires (UTC-3)
        IReadOnlyList<WhatsAppConversationalLoadFile> files = [new(Photos, 0, at0905.MessageId, "photo"), new(Photos, 1, at1905.MessageId, "photo")];
        var described = Described(at0905, at1905);

        var withoutZero = WhatsAppConversationalLoadFileStepPolicy.Remove("la de las 9:05", Form, [PhotosQuestion], files, described, "es", Zone);
        var afternoon = WhatsAppConversationalLoadFileStepPolicy.Remove("la de las 19:05", Form, [PhotosQuestion], files, described, "es", Zone);

        Assert.Equal([new(Photos, 0, at1905.MessageId, "photo")], withoutZero.Files);
        Assert.Equal("Saqué la foto de las 09:05.", withoutZero.Lead);
        Assert.Equal([new(Photos, 0, at0905.MessageId, "photo")], afternoon.Files);
        Assert.Equal("Saqué la foto de las 19:05.", afternoon.Lead);
    }

    [Fact]
    public void A_file_no_question_takes_or_a_load_full_of_files_is_said_and_stays_in_the_chat()
    {
        var ten = Enumerable.Range(0, WhatsAppConversationalLoad.MaxFiles).Select(position => new WhatsAppConversationalLoadFile(Receipt, position, Guid.NewGuid(), "document"))
            .ToArray();

        Assert.Equal("*Reporte de incidencia* no admite este archivo. Queda en el chat.", Arrive(Invoice, [PhotosQuestion], []).Lead);
        Assert.Equal("*Reporte de incidencia* no admite fotos. La foto queda en el chat.", Arrive(At1022, [], []).Lead);
        var full = Arrive(At1022, [new(Photos, "photo", "Fotos", 0, 10)], ten);
        Assert.Equal(("La carga ya tiene 10 archivos, el máximo. Sacá uno si querés sumar este.", ten.Length), (full.Lead, full.Files.Count));
    }

    [Fact]
    public void Using_what_a_file_says_gives_its_values_only_with_the_yes()
    {
        var cost = Guid.NewGuid();
        var pending = new WhatsAppConversationalLoadPending(WhatsAppConversationalLoadPendingKind.Use, Invoice.MessageId, [], new Dictionary<Guid, string> { [cost] = "85000" });

        var yes = Answer(pending, 0, "Sí, usarlo", [ReceiptQuestion], []);
        var no = Answer(pending, 1, "No", [ReceiptQuestion], []);

        Assert.Equal("85000", yes!.Use![cost]);
        Assert.Equal(("Listo, no lo uso.", (IReadOnlyDictionary<Guid, string>?)null), (no!.Lead, no.Use));
    }

    [Fact]
    public void A_tap_whose_place_no_longer_reads_as_its_title_is_an_old_button()
    {
        var asked = Arrive(At1022, [PhotosQuestion, TicketQuestion], []);

        Assert.Null(Answer(asked.Pending!, 1, "Fotos", [PhotosQuestion, TicketQuestion], []));
        Assert.Null(Answer(asked.Pending!, 2, "Otra", [PhotosQuestion, TicketQuestion], []));
    }

    [Fact]
    public void The_summary_names_a_question_of_files_and_marks_it_changed_when_its_files_changed()
    {
        IReadOnlyList<WhatsAppConversationalLoadFile> before = [new(Photos, 0, At1022.MessageId, "photo")];
        IReadOnlyList<WhatsAppConversationalLoadFile> after = [.. before, new(Photos, 1, At1034.MessageId, "photo")];

        Assert.Equal(("2 (las de las 10:22 y 10:34)", 2, true), WhatsAppConversationalLoadFileStepPolicy.Line(Photos, before, after, Described(), "es", Zone));
        Assert.Equal(("1 (la de las 10:22)", 1, false), WhatsAppConversationalLoadFileStepPolicy.Line(Photos, before, before, Described(), "es", Zone));
        Assert.Equal(((string?)null, 0, false), WhatsAppConversationalLoadFileStepPolicy.Line(Receipt, before, after, Described(), "es", Zone));
    }

    private static WhatsAppConversationalLoadGoneFile Photo(int hour, int minute) =>
        new(Guid.NewGuid(), true, "image.jpg", new(2026, 12, 14, hour, minute, 0, DateTimeKind.Utc));

    private static Dictionary<Guid, WhatsAppConversationalLoadGoneFile> Described(params WhatsAppConversationalLoadGoneFile[] more) =>
        new[] { At1022, At1034, At1040, Budget, Invoice }.Concat(more).DistinctBy(file => file.MessageId).ToDictionary(file => file.MessageId);

    private static WhatsAppConversationalLoadFileStep Arrive(WhatsAppConversationalLoadGoneFile arrived, IReadOnlyList<WhatsAppConversationalLoadFileQuestion> questions,
        IReadOnlyList<WhatsAppConversationalLoadFile> files) =>
        WhatsAppConversationalLoadFileStepPolicy.Arrive(arrived, Form, questions, files, Described(arrived), "es", Zone);

    private static WhatsAppConversationalLoadFileStep? Answer(WhatsAppConversationalLoadPending pending, int place, string title,
        IReadOnlyList<WhatsAppConversationalLoadFileQuestion> questions, IReadOnlyList<WhatsAppConversationalLoadFile> files, WhatsAppConversationalLoadGoneFile? arrived = null) =>
        WhatsAppConversationalLoadFileStepPolicy.Answer(pending, place, title, Form, questions, files, arrived is null ? Described() : Described(arrived), "es", Zone);
}
