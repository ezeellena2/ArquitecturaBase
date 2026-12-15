using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

// AB-338, E5 (rules 2 and 3): where a photo or a document of the chat goes in a load. A photo goes to the questions of photos (to one of
// documents only when the version has none); a PDF or a Word, only to one of documents. More than one asks which; one with room takes
// it; a full one that takes one asks to replace it, and one that takes more asks which to take out. A load holds at most ten files, and
// a file is never in it twice. Taking a file out, or replacing it, keeps the others in their order. Pure.
public sealed class WhatsAppConversationalLoadFilePlacementTests
{
    private static readonly Guid Photos = Guid.Parse("0193a5c2-0000-7000-8000-000000000101");
    private static readonly Guid Receipt = Guid.Parse("0193a5c2-0000-7000-8000-000000000102");
    private static readonly Guid Ticket = Guid.Parse("0193a5c2-0000-7000-8000-000000000103");
    private static readonly Guid New = Guid.Parse("0193a5c2-0000-7000-8000-000000000201");

    private static readonly WhatsAppConversationalLoadFileQuestion PhotosQuestion = new(Photos, "photo", "Fotos", 0, 3);
    private static readonly WhatsAppConversationalLoadFileQuestion ReceiptQuestion = new(Receipt, "document", "Comprobante", 0, 1);
    private static readonly WhatsAppConversationalLoadFileQuestion TicketQuestion = new(Ticket, "photo", "Foto del ticket", 1, 1);

    [Fact]
    public void A_photo_goes_to_the_one_question_of_photos_even_when_a_question_of_documents_takes_images()
    {
        var placement = Place(photo: true, [PhotosQuestion, ReceiptQuestion], []);

        Assert.Equal(WhatsAppConversationalLoadPlacementKind.Attach, placement.Kind);
        Assert.Equal([Photos], placement.FieldIds);
    }

    [Fact]
    public void A_photo_goes_to_a_question_of_documents_when_the_version_has_none_of_photos()
    {
        var placement = Place(photo: true, [ReceiptQuestion], []);

        Assert.Equal(WhatsAppConversationalLoadPlacementKind.Attach, placement.Kind);
        Assert.Equal([Receipt], placement.FieldIds);
    }

    [Fact]
    public void A_pdf_never_goes_to_a_question_of_photos()
    {
        Assert.Equal(WhatsAppConversationalLoadPlacementKind.NoQuestion, Place(photo: false, [PhotosQuestion], []).Kind);
        Assert.Equal(WhatsAppConversationalLoadPlacementKind.NoQuestion, Place(photo: true, [], []).Kind);
    }

    [Fact]
    public void With_two_questions_that_take_it_it_asks_which_in_the_order_of_the_version()
    {
        var placement = Place(photo: true, [TicketQuestion, PhotosQuestion, ReceiptQuestion], []);

        Assert.Equal(WhatsAppConversationalLoadPlacementKind.Ask, placement.Kind);
        Assert.Equal([Ticket, Photos], placement.FieldIds);
        var chosen = Place(photo: true, [TicketQuestion, PhotosQuestion], [], Photos);
        Assert.Equal(WhatsAppConversationalLoadPlacementKind.Attach, chosen.Kind);
        Assert.Equal([Photos], chosen.FieldIds);
    }

    [Fact]
    public void A_full_question_that_takes_one_asks_to_replace_it_and_one_that_takes_more_asks_which_to_take_out()
    {
        var replaced = Guid.NewGuid();
        var replace = Place(photo: false, [ReceiptQuestion], [new(Receipt, 0, replaced, "document")]);
        var full = Place(photo: true, [PhotosQuestion], [.. Enumerable.Range(0, 3).Select(position => new WhatsAppConversationalLoadFile(Photos, position, Guid.NewGuid(), "photo"))]);

        Assert.Equal((WhatsAppConversationalLoadPlacementKind.Replace, (Guid?)replaced), (replace.Kind, replace.Replaced));
        Assert.Equal(WhatsAppConversationalLoadPlacementKind.Room, full.Kind);
        Assert.Equal([Photos], full.FieldIds);
    }

    [Fact]
    public void A_load_with_ten_files_takes_no_other_and_a_file_already_in_it_is_not_added_again()
    {
        var ten = Enumerable.Range(0, WhatsAppConversationalLoad.MaxFiles).Select(position => new WhatsAppConversationalLoadFile(Receipt, position, Guid.NewGuid(), "document")).ToArray();
        var wide = new WhatsAppConversationalLoadFileQuestion(Photos, "photo", "Fotos", 0, 20);

        Assert.Equal(WhatsAppConversationalLoadPlacementKind.LoadFull, Place(photo: true, [wide], ten).Kind);
        Assert.Equal(WhatsAppConversationalLoadPlacementKind.Already, Place(photo: true, [wide], [new(Photos, 0, New, "photo")]).Kind);
        // When the target multi-file question is itself full, making room swaps one out without exceeding the load's ten files.
        var threePhotosAndSevenDocs = Enumerable.Range(0, 3).Select(position => new WhatsAppConversationalLoadFile(Photos, position, Guid.NewGuid(), "photo"))
            .Concat(Enumerable.Range(0, 7).Select(position => new WhatsAppConversationalLoadFile(Receipt, position, Guid.NewGuid(), "document")))
            .ToArray();
        Assert.Equal(WhatsAppConversationalLoadPlacementKind.Room, Place(photo: true, [PhotosQuestion], threePhotosAndSevenDocs).Kind);
    }

    [Fact]
    public void Attaching_taking_out_and_replacing_keep_each_question_numbered_in_order()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        IReadOnlyList<WhatsAppConversationalLoadFile> files = [new(Photos, 0, first, "photo"), new(Receipt, 0, second, "document")];

        var attached = WhatsAppConversationalLoadFilePolicy.Attach(files, Photos, "photo", New);
        var removed = WhatsAppConversationalLoadFilePolicy.Remove(attached, first);
        var replaced = WhatsAppConversationalLoadFilePolicy.Replace(removed, second, first);

        Assert.Equal([new(Photos, 0, first, "photo"), new(Receipt, 0, second, "document"), new(Photos, 1, New, "photo")], attached);
        Assert.Equal([new(Receipt, 0, second, "document"), new(Photos, 0, New, "photo")], removed);
        Assert.Equal([new(Receipt, 0, first, "document"), new(Photos, 0, New, "photo")], replaced);
    }

    private static WhatsAppConversationalLoadPlacement Place(bool photo, IReadOnlyList<WhatsAppConversationalLoadFileQuestion> questions,
        IReadOnlyList<WhatsAppConversationalLoadFile> files, Guid? fieldId = null) =>
        WhatsAppConversationalLoadFilePolicy.Place(photo, New, questions, files, fieldId);
}
