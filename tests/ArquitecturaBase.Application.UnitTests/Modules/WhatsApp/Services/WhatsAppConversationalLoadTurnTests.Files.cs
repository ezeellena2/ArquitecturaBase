using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

// AB-338, E5 (tables CC2, CC3 and CC5): the turn of a load with the photos and documents of the chat, through the real dispatch. A photo
// alone is attached by the server, without the model and without counting it; with its text (an audio before or after it, already
// transcribed) the model takes the text and the server the photo. Two questions of photos ask which, a tap answers; «sacá la foto»
// takes it out by its time; a PDF that was read is attached, and what it says is offered, never taken without the yes; cancelling
// leaves the file in the chat.
public sealed partial class WhatsAppConversationalLoadTurnTests
{
    private static readonly Guid PhotosField = Guid.Parse("0193b000-0000-7000-8000-000000000011");
    private static readonly Guid TicketField = Guid.Parse("0193b000-0000-7000-8000-000000000012");
    private static readonly Guid ReceiptField = Guid.Parse("0193b000-0000-7000-8000-000000000013");
    private static readonly Guid CostField = Guid.Parse("0193b000-0000-7000-8000-000000000014");

    [Fact]
    public async Task A_spreadsheet_during_a_load_goes_to_the_general_turn_and_leaves_the_load_as_it_was()
    {
        var arranged = await BuildAsync("Armame un catálogo con esta planilla", ("motivo", "Se rompió la persiana"));
        var host = arranged.Host;
        Assert.True(arranged.Load.Pause());
        var revision = arranged.Load.Revision;
        var source = host.Reader.Source!;
        var sheet = new StructuredSpreadsheet("datos.csv", StructuredSpreadsheetKind.Csv, "text/csv", 27, new string('c', 64), "", 3, 2,
            [new(1, new Dictionary<string, string> { ["A"] = "Código", ["B"] = "Texto" })]);
        host.Reader.Source = source with
        {
            Kind = WhatsAppMessageKind.Spreadsheet,
            Spreadsheet = new(source.Id, $"whatsapp/documents/{source.Id:N}.csv", sheet.FileName, sheet.Size, sheet.Sha256,
                source.ContentExpiresAtUtc, JsonSerializer.Serialize(sheet, JsonSerializerOptions.Web))
        };

        var result = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Value);
        Assert.True(result.Value.ShouldSubmit);
        var operation = result.Value.Operation;
        Assert.NotNull(operation);
        Assert.Equal(source.Body, operation.Text);
        Assert.Equal(WhatsAppAssistantContextFixture.GeneralCapabilities, operation.Context.AllowedCapabilities);
        Assert.Null(operation.Context.PreloadedCapabilities);
        Assert.NotNull(operation.Attachment);
        Assert.NotNull(operation.Attachment.Spreadsheet);
        Assert.Equal(("datos.csv", "Código"), (operation.Attachment.Name, operation.Attachment.Spreadsheet.Rows[0].Cells["A"]));
        var row = Assert.Single(host.Requests.Rows);
        Assert.Equal((result.Value.RequestId, WhatsAppAssistantRequestState.Pending, (Guid?)source.Id), (row.RequestId, row.State, row.AttachmentMessageId));
        Assert.Same(arranged.Load, host.Conversation.Load);
        Assert.Equal((WhatsAppConversationalLoadState.Paused, revision, 0), (arranged.Load.State, arranged.Load.Revision, arranged.Load.InterpretedCount));
        Assert.Equal("Se rompió la persiana", arranged.Load.Values["motivo"]);
        Assert.Empty(host.Conversation.Outgoing);
    }

    [Fact]
    public async Task A_photo_alone_is_attached_by_the_server_without_the_model_and_the_summary_counts_it()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), photos: 3);
        var photo = Photo(arranged, 5);

        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.False(work.Value!.ShouldSubmit);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, work.Value.RequestId, Ct)).IsSuccess);

        Assert.Equal([new(PhotosField, 0, photo, "photo")], arranged.Load.Files);
        Assert.Equal(0, arranged.Load.InterpretedCount);
        var summary = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.StartsWith("Sumé la foto a *Fotos* (1 de 3).\n\n*Reporte de incidencia* · revisá antes de confirmar", summary.Body, StringComparison.Ordinal);
        Assert.Contains($"*Fotos:* 1 (la de las {Time(arranged, photo)})", summary.Body, StringComparison.Ordinal);
        Assert.Equal(["Confirmar", "Cambiar algo", "Cancelar"], summary.QuickReplies.Select(reply => reply.Title));
    }

    // «Un audio antes o después de una foto se empareja bien»: the source carries the photo and the transcription as its text.
    [Fact]
    public async Task A_photo_with_its_audio_attaches_the_photo_and_takes_what_the_audio_said()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026")]);
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), photos: 3);
        var photo = Photo(arranged, 5, said: "la prioridad es alta");
        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.True(work.Value!.ShouldSubmit);
        Assert.Equal("la prioridad es alta", work.Value.Operation!.Text);
        arranged = arranged with { RequestId = work.Value.RequestId };

        Assert.True((await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Priority, "alta", "alta"))).IsSuccess);

        Assert.Equal([new(PhotosField, 0, photo, "photo")], arranged.Load.Files);
        Assert.Equal(1, arranged.Load.InterpretedCount);
        Assert.StartsWith("Sumé la foto a *Fotos* (1 de 3).", Assert.Single(arranged.Host.Conversation.Outgoing).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_two_questions_of_photos_it_asks_which_and_the_tap_on_one_attaches_it_there()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), photos: 3, ticket: true);
        var photo = Photo(arranged, 5);
        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, work.Value!.RequestId, Ct)).IsSuccess);

        var asked = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal("¿En qué pregunta va la foto?", asked.Body);
        Assert.Equal(["Fotos", "Foto del ticket"], asked.QuickReplies.Select(reply => reply.Title));
        Assert.Empty(arranged.Load.Files);
        Assert.Equal(WhatsAppConversationalLoadPendingKind.Question, arranged.Load.Pending!.Kind);

        arranged.Host.Conversation.Outgoing.Clear();
        arranged.Host.Requests.Rows.Clear();
        arranged.Host.Reader.Source = arranged.Host.Reader.Source! with { Document = null };
        Tapped(arranged, arranged.Load.Revision, 1, "Foto del ticket");
        var tap = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, tap.Value!.RequestId, Ct)).IsSuccess);

        Assert.Equal([new(TicketField, 0, photo, "photo")], arranged.Load.Files);
        Assert.Null(arranged.Load.Pending);
        Assert.StartsWith("Sumé la foto a *Foto del ticket*.", Assert.Single(arranged.Host.Conversation.Outgoing).Body, StringComparison.Ordinal);
    }

    // CC3 «Quitar un adjunto»: by its time, and the summary marks it changed.
    [Fact]
    public async Task Taking_a_photo_out_by_its_time_leaves_the_other_and_marks_the_question_changed()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var first = Stored(arranged, 20);
        var second = Stored(arranged, 8);
        var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        Assert.True(arranged.Load.Propose(arranged.Load.Values, [new(PhotosField, 0, first, "photo"), new(PhotosField, 1, second, "photo")], now, 24).IsSuccess);
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), photos: 3);
        arranged = arranged with { RequestId = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!.RequestId };

        Assert.True((await CompleteRemovingAsync(arranged, $"la de las {Time(arranged, second)}")).IsSuccess);

        Assert.Equal([new(PhotosField, 0, first, "photo")], arranged.Load.Files);
        var summary = Assert.Single(arranged.Host.Conversation.Outgoing).Body;
        Assert.StartsWith($"Saqué la foto de las {Time(arranged, second)}.", summary, StringComparison.Ordinal);
        Assert.Contains($"*Fotos:* 1 (la de las {Time(arranged, first)}) (cambió)", summary, StringComparison.Ordinal);
    }

    // CC2 «Un PDF con datos»: attached without reading it into the load; what it says is offered and taken only with the yes.
    [Fact]
    public async Task A_pdf_that_was_read_is_attached_and_what_it_says_is_taken_only_after_the_yes()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var withCost = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026"), ("costo", "$ 85.000,00")),
            receipt: true);
        var withoutCost = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), receipt: true);
        arranged.Proposals.Then.Enqueue(withCost);
        arranged.Proposals.Made = withoutCost;
        var pdf = Pdf(arranged);
        arranged = arranged with { RequestId = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!.RequestId };

        Assert.True((await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (CostField, "85000", null))).IsSuccess);

        Assert.Equal([new(ReceiptField, 0, pdf, "document")], arranged.Load.Files);
        Assert.False(arranged.Load.Values.ContainsKey("costo"));
        var asked = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal("Lo adjunto en *Comprobante*.\n\nEl archivo trae *$ 85.000,00*. ¿Lo uso como *Costo estimado*?", asked.Body);
        Assert.Equal(["Sí, usarlo", "No"], asked.QuickReplies.Select(reply => reply.Title));

        arranged.Host.Conversation.Outgoing.Clear();
        arranged.Host.Requests.Rows.Clear();
        arranged.Proposals.Then.Enqueue(withoutCost);
        arranged.Proposals.Made = withCost with { Answers = new Dictionary<string, string>(withCost.Answers) { ["costo"] = "85000" } };
        arranged.Host.Reader.Source = arranged.Host.Reader.Source! with { Document = null };
        Tapped(arranged, arranged.Load.Revision, 0, "Sí, usarlo");
        var tap = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, tap.Value!.RequestId, Ct)).IsSuccess);

        Assert.Equal("85000", arranged.Load.Values["costo"]);
        Assert.DoesNotContain("(revisá)", Assert.Single(arranged.Host.Conversation.Outgoing).Body, StringComparison.Ordinal);
    }

    // Cancelling while a file came (or while it was being read): the load ends and the file stays in the chat.
    [Fact]
    public async Task Cancelling_with_a_file_in_the_same_turn_leaves_the_file_out_of_the_load()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana")]);
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana")), photos: 3);
        Photo(arranged, 5, said: "cancelá, no va más");
        arranged = arranged with { RequestId = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!.RequestId };

        Assert.True((await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Cancel)).IsSuccess);

        Assert.Equal(WhatsAppConversationalLoadState.Cancelled, arranged.Load.State);
        Assert.Empty(arranged.Load.Files);
        Assert.Equal("Cancelé la carga de *Reporte de incidencia*. No se guardó nada.", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    // Review of 2026-12-14: a question of files counts as answered only with its minimum, also when it is not required but has one.
    [Fact]
    public async Task A_question_of_photos_with_a_minimum_is_missing_until_it_has_that_many()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var first = Stored(arranged, 5);
        var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        Assert.True(arranged.Load.Propose(arranged.Load.Values, [new(PhotosField, 0, first, "photo")], now, 24).IsSuccess);
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), photos: 3, minPhotos: 2);
        arranged = arranged with { RequestId = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!.RequestId };

        Assert.True((await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Reason, "Se rompió la persiana", null))).IsSuccess);

        var asked = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Equal("Falta *Fotos*.\n\nMandame *Fotos* por acá: hacen falta al menos 2.", asked.Body);
        Assert.Empty(asked.QuickReplies);
    }

    // A2: tapping FORM_LOAD_ANSWER on a missing choice question when the load already holds a photo describes the photo in the summary.
    [Fact]
    public async Task A_tap_on_a_missing_option_when_the_load_already_has_a_photo_shows_the_photo_time_in_the_summary()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026")]);
        var photo = Stored(arranged, 5);
        var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        Assert.True(arranged.Load.Propose(arranged.Load.Values, [new(PhotosField, 0, photo, "photo")], now, 24).IsSuccess);
        var asked = WithFiles(Made(("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026")), photos: 3);
        arranged.Proposals.Then.Enqueue(asked);
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), photos: 3);
        Tapped(arranged, arranged.Load.Revision, 0, "Alta");

        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, work.Value!.RequestId, Ct)).IsSuccess);

        var summary = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Contains($"*Fotos:* 1 (la de las {Time(arranged, photo)})", summary.Body, StringComparison.Ordinal);
        Assert.Equal("Alta", arranged.Load.Values["prioridad"]);
    }

    // A2 & M4: moving a load with photos to a version whose cap is smaller describes the kept photo and trims the excess without failing.
    [Fact]
    public async Task Answering_a_version_move_with_photos_describes_them_and_trims_any_excess_over_the_new_maximum()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var first = Stored(arranged, 15);
        var second = Stored(arranged, 5);
        var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        Assert.True(arranged.Load.Propose(arranged.Load.Values, [new(PhotosField, 0, first, "photo"), new(PhotosField, 1, second, "photo")], now, 24).IsSuccess);
        var moved = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), photos: 1);
        var turns = new WhatsAppConversationalLoadTurnPolicy(new Loads(arranged.Host.Conversation), new(arranged.Proposals, arranged.Files),
            new(FakeWhatsAppSettings.With(), arranged.Agents), arranged.Host.Conversation, arranged.Host.Requests, arranged.Host.Context.Clock, arranged.Outbox);
        var contact = arranged.Host.Context.Contact;
        var row = WhatsAppAssistantRequest.Create(Guid.NewGuid(), contact.Id, Guid.NewGuid(), contact.UserId!.Value, contact.UserId.Value,
            WhatsAppAssistantRequestKind.Automatic, contact.ModeRevision, contact.LinkRevision, "{}", now, now.AddDays(1));
        arranged.Host.Requests.Add(row);

        var result = await turns.AnswerMovedAsync(contact, row, arranged.Load, Guid.NewGuid(), moved, Ct, "America/New_York");

        Assert.Equal(WhatsAppConversationalLoadTurnResult.Answered, result);
        Assert.Equal([new(PhotosField, 0, first, "photo")], arranged.Load.Files);
        var summary = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Contains($"*Fotos:* 1 (la de las {Time(arranged, first)}) (cambió)", summary.Body, StringComparison.Ordinal);
    }

    // A3: tapping «No» on AskUse clears Pending and advances Revision so the next missing option's button is accepted cleanly.
    [Fact]
    public async Task Tapping_no_on_using_a_read_file_clears_pending_advances_the_revision_and_lets_the_next_option_tap_succeed()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026")]);
        var withCost = WithFiles(Made(("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026"), ("costo", "$ 85.000,00")), receipt: true);
        var withoutCost = WithFiles(Made(("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026")), receipt: true);
        arranged.Proposals.Then.Enqueue(withCost);
        arranged.Proposals.Made = withoutCost;
        Pdf(arranged);
        arranged = arranged with { RequestId = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!.RequestId };
        Assert.True((await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (CostField, "85000", null))).IsSuccess);
        Assert.Equal(WhatsAppConversationalLoadPendingKind.Use, arranged.Load.Pending!.Kind);
        var askedRevision = arranged.Load.Revision;

        arranged.Host.Conversation.Outgoing.Clear();
        arranged.Host.Requests.Rows.Clear();
        arranged.Proposals.Made = withoutCost;
        arranged.Host.Reader.Source = arranged.Host.Reader.Source! with { Document = null };
        Tapped(arranged, askedRevision, 1, "No");
        var noTap = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, noTap.Value!.RequestId, Ct)).IsSuccess);

        Assert.Null(arranged.Load.Pending);
        Assert.Equal(askedRevision + 1, arranged.Load.Revision);
        var missingPriority = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.Contains("Elegí *Prioridad*.", missingPriority.Body, StringComparison.Ordinal);
        Assert.Equal(["Alta", "Media", "Baja"], missingPriority.QuickReplies.Select(reply => reply.Title));

        arranged.Host.Conversation.Outgoing.Clear();
        arranged.Host.Requests.Rows.Clear();
        arranged.Proposals.Then.Enqueue(withoutCost);
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), receipt: true);
        Tapped(arranged, arranged.Load.Revision, 0, "Alta");
        var priorityTap = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, priorityTap.Value!.RequestId, Ct)).IsSuccess);

        Assert.Equal("Alta", arranged.Load.Values["prioridad"]);
        Assert.DoesNotContain("Ese resumen ya cambió", Assert.Single(arranged.Host.Conversation.Outgoing).Body, StringComparison.Ordinal);
    }

    // A5: an attached file whose copy expired leaves the load before the summary and its required question is asked again.
    [Fact]
    public async Task An_expired_file_leaves_the_load_before_the_summary_with_its_notice_and_asks_again_when_under_the_minimum()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var expiredPhoto = Stored(arranged, 10);
        var expiredTime = Time(arranged, expiredPhoto);
        var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        Assert.True(arranged.Load.Propose(arranged.Load.Values, [new(PhotosField, 0, expiredPhoto, "photo")], now, 24).IsSuccess);
        // Retention window passed for that message's copy.
        arranged.Files.Rows[expiredPhoto] = arranged.Files.Rows[expiredPhoto] with { StorageKey = null };
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), photos: 3, minPhotos: 1);
        arranged = arranged with { RequestId = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!.RequestId };

        Assert.True((await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Confirm)).IsSuccess);

        Assert.Empty(arranged.Load.Files);
        var reply = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.StartsWith($"La foto de las {expiredTime} ya no está guardada. Mandala de nuevo si la querés sumar.", reply.Body, StringComparison.Ordinal);
        Assert.Contains("Mandame *Fotos* por acá.", reply.Body, StringComparison.Ordinal);
        Assert.Empty(reply.QuickReplies);
    }

    // A5: answering a Pending Replace when the incoming file lost its copy keeps the previous file, clears Pending and tells the person.
    [Fact]
    public async Task Answering_a_pending_replace_when_the_new_file_expired_keeps_the_previous_one_and_clears_pending()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        var keptPdf = Guid.NewGuid();
        var expiredPdf = Guid.NewGuid();
        arranged.Files.Rows[keptPdf] = new()
        {
            MessageId = keptPdf, ContactId = arranged.ContactId, OccurredAtUtc = now.AddMinutes(-10), FileName = "presupuesto.pdf",
            ContentType = "application/pdf", StorageKey = $"whatsapp/documents/{keptPdf:N}.pdf", CopySha256 = new string('a', 64),
        };
        arranged.Files.Rows[expiredPdf] = new()
        {
            MessageId = expiredPdf, ContactId = arranged.ContactId, OccurredAtUtc = now.AddMinutes(-2), FileName = "factura_02.pdf",
            ContentType = "application/pdf", StorageKey = null, CopySha256 = null,
        };
        Assert.True(arranged.Load.Propose(arranged.Load.Values, [new(ReceiptField, 0, keptPdf, "document")], now, 24,
            new(WhatsAppConversationalLoadPendingKind.Replace, expiredPdf, [ReceiptField])).IsSuccess);
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), receipt: true);
        Tapped(arranged, arranged.Load.Revision, 0, "Reemplazar");

        var tap = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);
        Assert.True((await arranged.Dispatch.CompleteConfiguredAsync(arranged.ContactId, tap.Value!.RequestId, Ct)).IsSuccess);

        Assert.Equal([new(ReceiptField, 0, keptPdf, "document")], arranged.Load.Files);
        Assert.Null(arranged.Load.Pending);
        var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
        Assert.StartsWith("El documento factura\u200C_\u200C02.pdf ya no está guardado.", outgoing.Body, StringComparison.Ordinal);
        Assert.Contains("*Comprobante:* presupuesto.pdf", outgoing.Body, StringComparison.Ordinal);
    }

    // A6: AskUse ignores Problems and unchanged values, and whole-word/number matching does not let «No sé», «norte» or «10:20» skip AskUse.
    [Fact]
    public async Task Ask_use_ignores_problems_and_unchanged_values_and_checks_whole_words_and_numbers()
    {
        var stopField = Guid.Parse("0193b000-0000-7000-8000-000000000015");
        var arranged = await BuildAsync(said: "No sé qué pasó a las 10:20 en sucursal norte",
            values: [("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026")]);
        var baseMade = WithFiles(Made(("motivo", "Se rompió la persiana"), ("cuando", "13/12/2026")), receipt: true);
        var withStopAndCost = baseMade with
        {
            Answers = new Dictionary<string, string>(baseMade.Answers) { ["costo"] = "10", ["parada"] = "false" },
            Lines =
            [
                .. baseMade.Lines.Select(line => line.FieldId == CostField ? line with { Display = "10" } : line),
                new(stopField, "parada", "boolean", "Requiere parada", null, false, "No", false, false, null),
            ],
            Problems = [new(Priority, "Forms.Record.NotAnOption")],
        };
        var withoutOffered = baseMade with
        {
            Lines = [.. baseMade.Lines, new(stopField, "parada", "boolean", "Requiere parada", null, false, null, false, false, null)],
            Problems = [new(Priority, "Forms.Record.NotAnOption")],
        };
        arranged.Proposals.Then.Enqueue(withStopAndCost);
        arranged.Proposals.Made = withoutOffered;
        Pdf(arranged);
        arranged.Host.Reader.Source = arranged.Host.Reader.Source! with
        {
            Body = "No sé qué pasó a las 10:20 en sucursal norte",
            State = WhatsAppAssistantSourceState.Ready,
        };
        arranged = arranged with { RequestId = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!.RequestId };

        Assert.True((await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change,
            (Reason, "Se rompió la persiana", null),
            (Priority, "invalida", null),
            (CostField, "10", null),
            (stopField, "false", null))).IsSuccess);

        Assert.Equal([CostField, stopField], arranged.Load.Pending!.Values!.Keys.OrderBy(id => id));
        var outgoing = string.Join("\n", arranged.Host.Conversation.Outgoing.Select(message => message.Body));
        Assert.Contains("No tomé lo que dijiste para *Prioridad*.", outgoing, StringComparison.Ordinal);
        Assert.Contains("*Costo estimado:* 10", outgoing, StringComparison.Ordinal);
        Assert.Contains("*Requiere parada:* No", outgoing, StringComparison.Ordinal);
        Assert.DoesNotContain("*Qué pasó:*", outgoing, StringComparison.Ordinal);
    }

    // M1: a relinked contact closes the old load with EndForLink and an unread photo never passes an empty ReadingJson attachment to Work().
    [Fact]
    public async Task A_relinked_conversation_ends_the_previous_load_and_does_not_attach_an_unread_photo_to_the_general_turn()
    {
        var arranged = await BuildAsync();
        var contact = arranged.Host.Context.Contact;
        var subjectId = contact.UserId!.Value;
        contact.UnlinkUser();
        contact.LinkUser(subjectId);
        Photo(arranged, 2, said: "Hola, necesito cargar algo");

        var work = await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct);

        Assert.Equal((WhatsAppConversationalLoadState.Cancelled, WhatsAppConversationalLoadErrors.LinkChanged.Code),
            (arranged.Load.State, arranged.Load.ReasonCode));
        Assert.NotNull(work.Value?.Operation);
        Assert.DoesNotContain(WhatsAppAssistantAccessPolicy.LoadProposal, work.Value!.Operation!.Context.AllowedCapabilities);
        Assert.Null(work.Value.Operation.Attachment);
    }

    // M3: removing a photo by text while Pending is Room attaches the waiting photo in that question and clears Pending.
    [Fact]
    public async Task Removing_a_photo_by_text_while_making_room_attaches_the_waiting_photo_and_clears_pending()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var p1 = Stored(arranged, 30);
        var p2 = Stored(arranged, 20);
        var p3 = Stored(arranged, 10);
        var p4 = Stored(arranged, 2);
        var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        Assert.True(arranged.Load.Propose(arranged.Load.Values,
            [new(PhotosField, 0, p1, "photo"), new(PhotosField, 1, p2, "photo"), new(PhotosField, 2, p3, "photo")],
            now, 24, new(WhatsAppConversationalLoadPendingKind.Room, p4, [PhotosField])).IsSuccess);
        arranged.Proposals.Made = WithFiles(Made(("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")), photos: 3);
        arranged = arranged with { RequestId = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!.RequestId };

        Assert.True((await CompleteRemovingAsync(arranged, $"la de las {Time(arranged, p1)}")).IsSuccess);

        Assert.Null(arranged.Load.Pending);
        Assert.Equal([p2, p3, p4], arranged.Load.Files.OrderBy(file => file.Position).Select(file => file.MessageId));
        var summary = Assert.Single(arranged.Host.Conversation.Outgoing).Body;
        Assert.StartsWith($"Saqué la foto de las {Time(arranged, p1)}. Sumé la foto a *Fotos* (3 de 3).", summary, StringComparison.Ordinal);
    }

    // M4: when a change hides a file question, its files are dropped so the summary and confirmation never carry hidden files.
    [Fact]
    public async Task Hiding_a_question_of_files_drops_its_files_from_the_load()
    {
        var arranged = await BuildAsync(values: [("motivo", "Se rompió la persiana"), ("prioridad", "Alta"), ("cuando", "13/12/2026")]);
        var ticketPhoto = Stored(arranged, 5);
        var now = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        Assert.True(arranged.Load.Propose(arranged.Load.Values, [new(TicketField, 0, ticketPhoto, "photo")], now, 24).IsSuccess);
        // TicketField is now hidden by a condition (absent from Lines and Reading.Questions).
        arranged.Proposals.Made = Made(("motivo", "Sin ticket"), ("prioridad", "Alta"), ("cuando", "13/12/2026"));
        arranged = arranged with { RequestId = (await arranged.Dispatch.PrepareAsync(arranged.ContactId, Ct)).Value!.RequestId };

        Assert.True((await CompleteAsync(arranged, WhatsAppConversationalLoadIntents.Change, (Reason, "Sin ticket", null))).IsSuccess);

        Assert.Empty(arranged.Load.Files);
    }

    // The latest message is a photo (or, with said, a photo with its request), stored and not read, as the reader brings it with a load.
    private static Guid Photo(Arranged arranged, int minutesAgo, string said = "")
    {
        var id = Stored(arranged, minutesAgo);
        var at = arranged.Files.Rows[id].OccurredAtUtc;
        arranged.Host.Reader.Source = arranged.Host.Reader.Source! with
        {
            Id = id, Body = said, Kind = WhatsAppMessageKind.ReceivedDocument, OccurredAtUtc = at,
            State = said.Length == 0 ? WhatsAppAssistantSourceState.Alone : WhatsAppAssistantSourceState.Ready,
            Document = new(id, $"whatsapp/documents/{id:N}.jpg", "image.jpg", 3, new string('d', 64), null, at.AddDays(90), "") { ReceivedAtUtc = at },
        };
        return id;
    }

    private static Guid Pdf(Arranged arranged)
    {
        var at = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime;
        var id = Guid.NewGuid();
        arranged.Files.Rows[id] = new() { MessageId = id, ContactId = arranged.ContactId, OccurredAtUtc = at, FileName = "presupuesto-persiana.pdf",
            ContentType = "application/pdf", StorageKey = $"whatsapp/documents/{id:N}.pdf", CopySha256 = new string('e', 64) };
        arranged.Host.Reader.Source = arranged.Host.Reader.Source! with
        {
            Id = id, Body = "", Kind = WhatsAppMessageKind.ReceivedDocument, OccurredAtUtc = at, State = WhatsAppAssistantSourceState.Alone,
            Document = new(id, $"whatsapp/documents/{id:N}.pdf", "presupuesto-persiana.pdf", 3, new string('e', 64), 1, at.AddDays(90),
                JsonSerializer.Serialize(new StructuredDocumentReading(StructuredDocumentReadability.Readable, null, "es", "Total $ 85.000", false),
                    WhatsAppReceivedDocumentReadingPolicy.ReadingJson)) { ReceivedAtUtc = at },
        };
        return id;
    }

    // A photo of the chat as the documents' reader keeps it.
    private static Guid Stored(Arranged arranged, int minutesAgo)
    {
        var at = arranged.Host.Context.Clock.GetUtcNow().UtcDateTime.AddMinutes(-minutesAgo);
        var id = Guid.NewGuid();
        arranged.Files.Rows[id] = new() { MessageId = id, ContactId = arranged.ContactId, OccurredAtUtc = at, ContentType = "image/jpeg",
            StorageKey = $"whatsapp/documents/{id:N}.jpg", CopySha256 = new string('d', 64) };
        return id;
    }

    // A photo's time as the chat names it, in the business's zone of the conversation's context.
    private static string Time(Arranged arranged, Guid id) => TimeZoneInfo.ConvertTimeFromUtc(arranged.Files.Rows[id].OccurredAtUtc,
        TimeZoneInfo.FindSystemTimeZoneById("America/New_York")).ToString("HH:mm", CultureInfo.InvariantCulture);

    private static async Task<ArquitecturaBase.Domain.Results.Result> CompleteRemovingAsync(Arranged arranged, string file)
    {
        var host = arranged.Host;
        var outcome = host.Assistant.Outcome.Value;
        host.Assistant.Outcome = outcome with
        {
            RequestId = arranged.RequestId,
            Proposal = new AssistantObservedProposal(Guid.NewGuid(), Guid.NewGuid(), WhatsAppAssistantAccessPolicy.LoadProposal,
                new WhatsAppConversationalLoadProposalPayload(arranged.Load.Id, arranged.Load.Revision, WhatsAppConversationalLoadIntents.RemoveFile, []) { File = file },
                AssistantCapabilityRole.None),
            Proposals = [],
            Provenance = outcome.Provenance! with { ChannelId = "whatsapp-assistant" },
        };
        return await arranged.Dispatch.CompleteAsync(arranged.ContactId, arranged.RequestId, host.Assistant.Outcome, Ct);
    }

    // The form of the example with its questions of files: «Fotos» (up to photos), «Foto del ticket» (one), «Comprobante» (one document)
    // and «Costo estimado», optional, as the reading gives their minimum and maximum.
    private static StructuredConversationProposal WithFiles(StructuredConversationProposal made, int photos = 0, bool ticket = false, bool receipt = false,
        int minPhotos = 0)
    {
        List<StructuredConversationLine> lines = [.. made.Lines];
        List<StructuredConversationQuestion> read = [.. made.Reading.Questions];
        if (photos > 0)
        {
            lines.Add(new(PhotosField, "fotos", "photo", "Fotos", null, false, null, false, false, null));
            read.Add(new(PhotosField, "photo", "Fotos", null, false, null, null, minPhotos, photos));
        }
        if (ticket)
        {
            lines.Add(new(TicketField, "ticket", "photo", "Foto del ticket", null, false, null, false, false, null));
            read.Add(new(TicketField, "photo", "Foto del ticket", null, false, null, null, 0, 1));
        }
        if (receipt)
        {
            lines.Add(new(CostField, "costo", "number", "Costo estimado", null, false, made.Answers.GetValueOrDefault("costo"), false, false, null));
            lines.Add(new(ReceiptField, "comprobante", "document", "Comprobante", null, false, null, false, false, null));
            read.Add(new(ReceiptField, "document", "Comprobante", null, false, null, null, 0, 1));
        }
        return made with { Reading = made.Reading with { Questions = read }, Lines = lines };
    }

    // The documents' reader the load names its files by.
    private sealed class Documents : IWhatsAppReceivedDocumentReader
    {
        public Dictionary<Guid, WhatsAppReceivedDocumentSourceRow> Rows { get; } = [];

        public Task<WhatsAppReceivedDocumentSourceRow?> FindAsync(Guid contactId, Guid messageId, CancellationToken ct) =>
            Task.FromResult(Rows.GetValueOrDefault(messageId));

        public Task<IReadOnlyList<Guid>> ListRetainedMessageIdsAsync(IReadOnlyCollection<Guid> messageIds, DateTime cutoffUtc, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Guid>>([.. messageIds.Where(id => Rows.TryGetValue(id, out var row)
                && row.OccurredAtUtc > cutoffUtc && row.StorageKey is not null)]);

        public Task<IReadOnlyList<Guid>> ListPendingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, DateTime nowUtc, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<DateTime?> FindNextAttemptAtAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();

        public Task<WhatsAppReceivedDocumentSourceRow?> FindPendingAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();

        public Task<WhatsAppReceivedDocumentSourceRow?> FindByRequestAsync(Guid contactId, Guid requestId, CancellationToken ct) => throw new NotSupportedException();
    }
}
