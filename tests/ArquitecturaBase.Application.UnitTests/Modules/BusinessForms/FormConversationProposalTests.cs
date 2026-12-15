using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

/// <summary>
/// AB-338, E4 (rules 3 and 7, ADR 0037): what the owner makes of a load's turn. A change goes by FieldId and is kept by the question's
/// key; it is taken in the proposal mode of the one validator or left out with the code of why, and the rest stays. An option is taken
/// by its id or by the words of its name among what the person is offered; conditions, calculations and the option a catalog question
/// starts with are the server's.
/// </summary>
public sealed class FormConversationProposalTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly Guid High = Guid.NewGuid();
    private static readonly Guid Low = Guid.NewGuid();

    private static CanonicalFormField Question(string key, string type, bool required, string es, int? maxLength = null) =>
        new(Guid.NewGuid(), key, type, new Dictionary<string, string> { ["es"] = es, ["en"] = es + " (en)" }, null, required,
            type is "shortText" or "longText" ? maxLength ?? 300 : null, null);

    private static CanonicalFormField Priority() => Question("priority", "choice", true, "Prioridad") with
    {
        Options =
        [
            new(Low, new Dictionary<string, string> { ["es"] = "Baja", ["en"] = "Low" }),
            new(High, new Dictionary<string, string> { ["es"] = "Alta", ["en"] = "High" }),
        ],
    };

    private static FormEntryFixture Fixture(FormSection[]? sections, params CanonicalFormField[] questions)
    {
        var fixture = new FormEntryFixture(required: false);
        var catalog = FormDraftPolicy.Read<FormVersionSchema>(fixture.Catalogs.Version.SchemaJson!).Questions;
        fixture.SchemaJson = JsonSerializer.Serialize(new FormVersionSchema(1, [.. questions, .. catalog], sections), JsonSerializerOptions.Web);
        return fixture;
    }

    private static string CatalogKey(FormEntryFixture fixture) => "field_" + fixture.FieldId.ToString("N");

    // A load without values is the one starting: its first proposal fills the option a catalog question starts with.
    private static Task<StructuredConversationProposal?> Propose(FormEntryFixture fixture, Dictionary<string, string> answers,
        params (Guid FieldId, string? Value)[] changes) => Propose(fixture, answers, answers.Count == 0, changes);

    private static Task<StructuredConversationProposal?> Propose(FormEntryFixture fixture, Dictionary<string, string> answers, bool starting,
        params (Guid FieldId, string? Value)[] changes) =>
        fixture.Proposals.ProposeAsync(new(fixture.Catalogs.DefinitionId, fixture.Catalogs.Version.Id, fixture.Actor, "es", answers,
            new Dictionary<Guid, IReadOnlyList<string>>(), changes.Select(change => new StructuredConversationChange(change.FieldId, change.Value)).ToArray())
        { Starting = starting }, Ct);

    [Fact]
    public async Task Each_change_is_taken_by_its_question_kept_by_its_key_and_shown_as_the_person_reads_it()
    {
        var what = Question("what", "longText", true, "Qué pasó");
        var when = Question("when", "date", true, "Cuándo pasó");
        var cost = Question("cost", "decimal", false, "Costo estimado");
        var hurt = Question("hurt", "boolean", false, "Hay heridos");
        var priority = Priority();
        using var fixture = Fixture(null, what, priority, when, cost, hurt);

        var proposal = await Propose(fixture, [], (what.FieldId, "Se rompió la persiana"), (when.FieldId, "2026-12-12"),
            (cost.FieldId, "85000"), (hurt.FieldId, "true"), (priority.FieldId, "alta"));

        Assert.NotNull(proposal);
        Assert.Empty(proposal.Problems);
        Assert.Equal(new Dictionary<string, string>
        {
            ["what"] = "Se rompió la persiana", ["when"] = "2026-12-12", ["cost"] = "85000", ["hurt"] = "true",
            ["priority"] = High.ToString("D"),
        }, proposal.Answers);
        Assert.Equal(["Se rompió la persiana", "Alta", "12/12/2026", "85.000", "Sí", null], proposal.Lines.Select(line => line.Display));
        Assert.Equal([true, true, true, false, false, false], proposal.Lines.Select(line => line.Required));
        Assert.Equal("Alta", proposal.Reading.Questions.Single(question => question.FieldId == priority.FieldId).Title);
        Assert.Equal("2026-12-12", proposal.Reading.Questions.Single(question => question.FieldId == when.FieldId).Value);
    }

    [Fact]
    public async Task A_change_that_is_not_taken_says_why_and_leaves_the_rest_as_it_was()
    {
        var what = Question("what", "shortText", true, "Qué pasó", maxLength: 10);
        var when = Question("when", "date", true, "Cuándo pasó");
        var cost = Question("cost", "decimal", false, "Costo estimado");
        var hurt = Question("hurt", "boolean", false, "Hay heridos");
        var priority = Priority();
        using var fixture = Fixture(null, what, priority, when, cost, hurt);
        var before = new Dictionary<string, string> { ["when"] = "2026-12-10", ["cost"] = "10", ["priority"] = Low.ToString("D") };

        var proposal = await Propose(fixture, before, (what.FieldId, "Se rompió la persiana del depósito"), (when.FieldId, "ayer"),
            (cost.FieldId, "mucho"), (hurt.FieldId, "quizás"), (priority.FieldId, "Urgentísima"), (Guid.NewGuid(), "x"));

        Assert.NotNull(proposal);
        Assert.Equal(before, proposal.Answers);
        var reasons = proposal.Problems.ToDictionary(problem => problem.FieldId, problem => problem.Code);
        Assert.Equal(FormRecordErrors.TooLong.Code, reasons[what.FieldId]);
        Assert.Equal(FormRecordErrors.NotADate.Code, reasons[when.FieldId]);
        Assert.Equal(FormRecordErrors.NotANumber.Code, reasons[cost.FieldId]);
        Assert.Equal(FormRecordErrors.NotYesOrNo.Code, reasons[hurt.FieldId]);
        Assert.Equal(FormRecordErrors.NotAnOption.Code, reasons[priority.FieldId]);
        Assert.Equal(FormRecordErrors.NotAsked.Code, Assert.Single(reasons, reason => reason.Key != what.FieldId && reason.Key != when.FieldId
            && reason.Key != cost.FieldId && reason.Key != hurt.FieldId && reason.Key != priority.FieldId).Value);
    }

    [Fact]
    public async Task An_optional_question_is_emptied_and_a_required_one_cannot_be()
    {
        var when = Question("when", "date", true, "Cuándo pasó");
        var cost = Question("cost", "decimal", false, "Costo estimado");
        using var fixture = Fixture(null, when, cost);

        var proposal = await Propose(fixture, new() { ["when"] = "2026-12-10", ["cost"] = "10" }, (when.FieldId, null), (cost.FieldId, " "));

        Assert.Equal(new Dictionary<string, string> { ["when"] = "2026-12-10" }, proposal!.Answers);
        Assert.Equal(FormRecordErrors.AnswerRequired.Code, Assert.Single(proposal.Problems).Code);
    }

    [Fact]
    public async Task A_catalog_option_is_taken_by_the_words_of_its_name_among_what_the_person_is_offered()
    {
        using var fixture = Fixture(null);
        var depot = fixture.AddItem("Depósito", 1);
        fixture.AddItem("Sucursal Norte", 2);
        fixture.AddItem("Sucursal Sur", 3);

        var taken = await Propose(fixture, [], (fixture.FieldId, "deposito"));
        var ambiguous = await Propose(fixture, [], (fixture.FieldId, "Sucursal"));
        var missing = await Propose(fixture, [], (fixture.FieldId, "Galpón 3"));

        Assert.Equal(depot.Id.ToString("D"), taken!.Answers[CatalogKey(fixture)]);
        Assert.Equal("Depósito", Assert.Single(taken.Lines).Display);
        Assert.Equal(FormRecordErrors.AmbiguousOption.Code, Assert.Single(ambiguous!.Problems).Code);
        Assert.Equal(FormRecordErrors.NotAnOption.Code, Assert.Single(missing!.Problems).Code);
        // Still empty: asked with its three options.
        Assert.Equal(["Depósito", "Sucursal Norte", "Sucursal Sur"], Assert.Single(missing.Lines).Options!.Select(option => option.Title));
    }

    [Fact]
    public async Task An_option_no_longer_offered_leaves_the_load_with_its_reason_and_more_than_ten_are_asked_by_words()
    {
        using var fixture = Fixture(null);
        var turnedOff = fixture.AddItem("Galpón", 0);
        for (var index = 1; index <= 11; index++) fixture.AddItem("Lugar " + index, index);
        Assert.True(fixture.Catalogs.Catalog.SetManualItemActive(turnedOff, false).IsSuccess);

        var proposal = await Propose(fixture, new() { [CatalogKey(fixture)] = turnedOff.Id.ToString("D") });

        Assert.Empty(proposal!.Answers);
        // Not something the person said now: it is not told as a value not taken, the question is just asked again.
        Assert.Empty(proposal.Problems);
        var line = Assert.Single(proposal.Lines);
        Assert.Null(line.Display);
        Assert.Null(line.Options);
    }

    [Fact]
    public async Task A_hidden_question_is_neither_shown_nor_kept_and_a_calculation_is_shown_but_not_proposed()
    {
        var hurt = Question("hurt", "boolean", true, "Hay heridos");
        var how = Question("how", "shortText", true, "Cuántos") with { ShowWhen = new(hurt.FieldId, ["true"]) };
        var quantity = Question("quantity", "decimal", true, "Cantidad");
        var price = Question("price", "decimal", true, "Precio");
        var total = Question("total", "decimal", false, "Total") with { Calculation = new(FormCalculation.Multiply, [quantity.FieldId, price.FieldId]) };
        using var fixture = Fixture(null, hurt, how, quantity, price, total);

        var proposal = await Propose(fixture, new() { ["hurt"] = "true", ["how"] = "dos", ["quantity"] = "3", ["price"] = "2.5" },
            (hurt.FieldId, "false"), (total.FieldId, "9"));

        Assert.Equal(new Dictionary<string, string> { ["hurt"] = "false", ["quantity"] = "3", ["price"] = "2.5" }, proposal!.Answers);
        Assert.DoesNotContain(proposal.Lines, line => line.FieldId == how.FieldId);
        var computed = Assert.Single(proposal.Lines, line => line.FieldId == total.FieldId);
        Assert.True(computed.IsComputed);
        Assert.False(computed.Required);
        Assert.Equal("7,5", computed.Display);
        Assert.Equal(FormRecordErrors.NotAsked.Code, Assert.Single(proposal.Problems, problem => problem.FieldId == total.FieldId).Code);
        Assert.DoesNotContain(proposal.Problems, problem => problem.FieldId == how.FieldId);
        // The reading the assistant gets does not offer what is hidden.
        Assert.DoesNotContain(proposal.Reading.Questions, question => question.FieldId == how.FieldId);
    }

    [Fact]
    public async Task The_option_a_catalog_question_starts_with_fills_it_until_the_person_changes_it()
    {
        using var fixture = Fixture(null);
        var general = fixture.AddItem("General", 1);
        var other = fixture.AddItem("Otro", 2);
        var schema = FormDraftPolicy.Read<FormVersionSchema>(fixture.SchemaJson!);
        fixture.SchemaJson = JsonSerializer.Serialize(schema with
        {
            Questions = schema.Questions.Select(question => question.FieldId == fixture.FieldId
                ? question with { Source = question.Source! with { Default = general.Id } } : question).ToArray(),
        }, JsonSerializerOptions.Web);

        var started = await Propose(fixture, []);
        var changed = await Propose(fixture, started!.Answers.ToDictionary(), (fixture.FieldId, other.Id.ToString("D")));

        Assert.Equal(general.Id.ToString("D"), started.Answers[CatalogKey(fixture)]);
        Assert.True(Assert.Single(started.Lines).IsDefault);
        Assert.Equal("General", started.Lines[0].Display);
        Assert.False(Assert.Single(changed!.Lines).IsDefault);
        Assert.Equal("Otro", changed.Lines[0].Display);
    }

    [Fact]
    public async Task Each_line_says_the_section_it_is_in()
    {
        var what = Question("what", "shortText", true, "Qué pasó");
        var cost = Question("cost", "decimal", false, "Costo estimado");
        using var fixture = Fixture([new(1, new Dictionary<string, string> { ["es"] = "Costos", ["en"] = "Costs" })], what, cost);

        var proposal = await Propose(fixture, []);

        Assert.Equal([null, "Costos", "Costos"], proposal!.Lines.Select(line => line.Section));
    }

    [Fact]
    public async Task The_option_it_starts_with_stays_marked_while_nobody_changes_it_and_an_optional_one_can_be_emptied()
    {
        var what = Question("what", "shortText", true, "Qué pasó");
        using var fixture = Fixture(null, what);
        var general = fixture.AddItem("General", 1);
        var schema = FormDraftPolicy.Read<FormVersionSchema>(fixture.SchemaJson!);
        fixture.SchemaJson = JsonSerializer.Serialize(schema with
        {
            Questions = schema.Questions.Select(question => question.FieldId == fixture.FieldId
                ? question with { Source = question.Source! with { Default = general.Id } } : question).ToArray(),
        }, JsonSerializerOptions.Web);

        var started = await Propose(fixture, [], (what.FieldId, "Se rompió"));
        var again = await Propose(fixture, started!.Answers.ToDictionary(), starting: false);
        var emptied = await Propose(fixture, started.Answers.ToDictionary(), starting: false, (fixture.FieldId, null));
        var later = await Propose(fixture, emptied!.Answers.ToDictionary(), starting: false);

        Assert.True(Assert.Single(again!.Lines, line => line.FieldId == fixture.FieldId).IsDefault);
        Assert.False(emptied.Answers.ContainsKey(CatalogKey(fixture)));
        Assert.False(later!.Answers.ContainsKey(CatalogKey(fixture)));
        Assert.Null(Assert.Single(later.Lines, line => line.FieldId == fixture.FieldId).Display);
    }

    [Fact]
    public async Task In_a_catalog_longer_than_what_is_compared_only_its_whole_name_takes_an_option_and_some_of_its_words_ask()
    {
        using var fixture = Fixture(null);
        for (var index = 1; index <= 210; index++) fixture.AddItem("Lugar " + index.ToString("D3", System.Globalization.CultureInfo.InvariantCulture), index);
        var north = fixture.AddItem("Sucursal Norte", 300);
        var accented = fixture.AddItem("Depósito Central", 301);

        var some = await Propose(fixture, [], (fixture.FieldId, "norte"));
        fixture.ItemQueries.Clear();
        var unaccented = await Propose(fixture, [], (fixture.FieldId, "deposito central"));
        var unaccentedReads = fixture.ItemQueries.Count;
        fixture.ItemQueries.Clear();
        var exactAccented = await Propose(fixture, [], (fixture.FieldId, "Depósito Central"));
        var exactReads = fixture.ItemQueries.Count(query => query.Ids is null);
        var whole = await Propose(fixture, [], (fixture.FieldId, "sucursal norte"));

        Assert.Equal(FormRecordErrors.ExactOptionRequired.Code, Assert.Single(some!.Problems).Code);
        Assert.Equal(FormRecordErrors.ExactOptionRequired.Code, Assert.Single(unaccented!.Problems).Code);
        // 1 search + 4 pages compared (5 reads; plus 1 options check when still empty = 6 total ListItemsAsync calls).
        Assert.Equal(5, exactReads);
        Assert.Equal(6, unaccentedReads);
        Assert.Equal(accented.Id.ToString("D"), exactAccented!.Answers[CatalogKey(fixture)]);
        Assert.Equal(north.Id.ToString("D"), whole!.Answers[CatalogKey(fixture)]);
    }

    [Fact]
    public async Task A_text_that_cannot_be_saved_is_not_said_to_be_too_long()
    {
        var what = Question("what", "shortText", true, "Qué pasó", maxLength: 10);
        var unbounded = new CanonicalFormField(Guid.NewGuid(), "notes", "longText",
            new Dictionary<string, string> { ["es"] = "Notas", ["en"] = "Notes" }, null, false, null, null);
        using var fixture = Fixture(null, what, unbounded);

        var unsaved = await Propose(fixture, [], (what.FieldId, "ho\u0000la"), (unbounded.FieldId, "no\u0000tas"));
        var longer = await Propose(fixture, [], (what.FieldId, "una frase demasiado larga"));

        Assert.All(unsaved!.Problems, problem => Assert.Equal(FormRecordErrors.NotStorable.Code, problem.Code));
        Assert.Equal(2, unsaved.Problems.Count);
        Assert.Equal(FormRecordErrors.TooLong.Code, Assert.Single(longer!.Problems).Code);
    }

    [Fact]
    public async Task Choosing_the_initial_option_explicitly_clears_the_default_mark_and_moved_questions_fill_their_defaults()
    {
        using var fixture = Fixture(null);
        var general = fixture.AddItem("General", 1);
        var schema = FormDraftPolicy.Read<FormVersionSchema>(fixture.SchemaJson!);
        fixture.SchemaJson = JsonSerializer.Serialize(schema with
        {
            Questions = schema.Questions.Select(question => question.FieldId == fixture.FieldId
                ? question with { Source = question.Source! with { Default = general.Id } } : question).ToArray(),
        }, JsonSerializerOptions.Web);

        var explicitChoice = await fixture.Proposals.ProposeAsync(new(fixture.Catalogs.DefinitionId, fixture.Catalogs.Version.Id, fixture.Actor, "es",
            new Dictionary<string, string>(), new Dictionary<Guid, IReadOnlyList<string>>(), [new(fixture.FieldId, "General")])
        {
            Starting = true,
            DefaultFieldIds = [],
        }, Ct);
        var movedFill = await fixture.Proposals.ProposeAsync(new(fixture.Catalogs.DefinitionId, fixture.Catalogs.Version.Id, fixture.Actor, "es",
            new Dictionary<string, string>(), new Dictionary<Guid, IReadOnlyList<string>>(), [])
        {
            Starting = false,
            DefaultFieldIds = [],
            FillDefaultFieldIds = [fixture.FieldId],
        }, Ct);

        Assert.False(Assert.Single(explicitChoice!.Lines).IsDefault);
        Assert.True(Assert.Single(movedFill!.Lines).IsDefault);
        Assert.Equal(general.Id.ToString("D"), movedFill.Answers[CatalogKey(fixture)]);
    }
}
