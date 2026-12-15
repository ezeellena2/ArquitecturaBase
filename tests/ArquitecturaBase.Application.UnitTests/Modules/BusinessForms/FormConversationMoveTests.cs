using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// CC-D10 (AB-338): a load moves to the version conversed now with what follows by the identity of its questions.
public sealed class FormConversationMoveTests
{
    private static readonly Dictionary<string, string> Label = new() { ["es"] = "Pregunta" };

    private static CanonicalFormField Question(string key, string type, Guid? fieldId = null, Guid? catalog = null, params Guid[] options) =>
        new(fieldId ?? Guid.NewGuid(), key, type, Label, null, false, type == "shortText" ? 80 : null,
            options.Length == 0 ? null : options.Select(id => new CanonicalFormChoice(id, Label)).ToArray(),
            catalog is { } id2 ? new FormQuestionSource(id2) : null,
            type is "photo" or "document" ? new(0, 3, null) : null);

    private static string Schema(params CanonicalFormField[] fields) => JsonSerializer.Serialize(new FormVersionSchema(1, fields), JsonSerializerOptions.Web);

    private static (FormEntryFixture Fixture, Guid Next) Conversed(CanonicalFormField[] previous, CanonicalFormField[] next)
    {
        var fixture = new FormEntryFixture();
        fixture.SchemaJson = Schema(previous);
        var versionId = Guid.NewGuid();
        fixture.ConversationVersion = new(versionId, 2, "{}", "{}", "es", Schema(next));
        return (fixture, versionId);
    }

    private static Task<StructuredConversationVersionMove?> Move(FormEntryFixture fixture, Dictionary<string, string> answers, params Guid[] files) =>
        fixture.Move.FindAsync(fixture.Catalogs.DefinitionId, fixture.Catalogs.Version.Id, answers, files, CancellationToken.None);

    [Fact]
    public async Task A_question_that_stays_keeps_its_answer_under_its_new_key_and_one_that_left_does_not()
    {
        var name = Question("name", "shortText");
        var added = Question("new", "shortText");
        var (fixture, next) = Conversed([name, Question("old", "shortText")], [Question("fullName", "shortText", name.FieldId), added]);
        using var _ = fixture;

        var move = await Move(fixture, new() { ["name"] = "Ana", ["old"] = "gone", ["unknown"] = "x" });

        Assert.Equal(next, move!.VersionId);
        Assert.Equal(new Dictionary<string, string> { ["fullName"] = "Ana" }, move.Answers);
        Assert.Equal([added.FieldId], move.NewFieldIds);
        Assert.Empty(move.FileFieldIds);
    }

    [Fact]
    public async Task A_value_that_the_new_version_does_not_take_is_left_out()
    {
        var kept = Guid.NewGuid();
        var removed = Guid.NewGuid();
        var total = Question("total", "decimal");
        var colour = Question("colour", "choice", options: [kept, removed]);
        var size = Question("size", "choice", options: [kept]);
        var sum = Question("sum", "decimal");
        var (fixture, _) = Conversed([total, colour, size, sum],
            [total with { Type = "shortText", MaxLength = 3 }, colour with { Options = colour.Options!.Take(1).ToArray() }, size,
                sum with { Calculation = new(FormCalculation.Sum, [total.FieldId]) }]);
        using var disposed = fixture;

        var move = await Move(fixture,
            new() { ["total"] = "123456", ["colour"] = removed.ToString("D"), ["size"] = kept.ToString("D"), ["sum"] = "5" });

        Assert.Equal(new Dictionary<string, string> { ["size"] = kept.ToString("D") }, move!.Answers);
    }

    [Fact]
    public async Task A_catalog_option_that_no_longer_exists_is_left_out_and_an_active_one_follows()
    {
        using var fixture = new FormEntryFixture();
        var active = fixture.AddItem("Active", 1);
        var gone = fixture.AddItem("Gone", 2);
        fixture.Catalogs.Items.Remove(gone);
        var first = Question("first", "choice", catalog: fixture.Catalogs.Catalog.Id);
        var second = Question("second", "choice", catalog: fixture.Catalogs.Catalog.Id);
        var many = Question("many", "multiChoice", catalog: fixture.Catalogs.Catalog.Id);
        fixture.SchemaJson = Schema(first, second, many);
        fixture.ConversationVersion = new(Guid.NewGuid(), 2, "{}", "{}", "es", Schema(first, second, many));

        var move = await Move(fixture, new()
        {
            ["first"] = active.Id.ToString("D"), ["second"] = gone.Id.ToString("D"),
            ["many"] = JsonSerializer.Serialize(new[] { active.Id.ToString("D"), gone.Id.ToString("D") }),
        });

        Assert.Equal(new Dictionary<string, string> { ["first"] = active.Id.ToString("D") }, move!.Answers);
    }

    [Fact]
    public async Task A_file_follows_only_while_its_question_stays_a_photo_or_a_document()
    {
        var photo = Question("photo", "photo");
        var document = Question("document", "document");
        var replaced = Question("replaced", "photo");
        var (fixture, _) = Conversed([photo, document, replaced],
            [photo, Question("text", "shortText", document.FieldId), Question("other", "photo")]);
        using var disposed = fixture;

        var move = await Move(fixture, [], photo.FieldId, document.FieldId, replaced.FieldId);

        Assert.Equal([photo.FieldId], move!.FileFieldIds);
    }

    [Fact]
    public async Task Without_a_version_conversed_now_there_is_nowhere_to_move()
    {
        using var fixture = new FormEntryFixture();

        Assert.Null(await Move(fixture, new() { ["name"] = "Ana" }));
    }
}
