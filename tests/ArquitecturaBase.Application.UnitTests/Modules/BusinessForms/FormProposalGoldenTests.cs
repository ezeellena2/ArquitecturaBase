using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

/// <summary>
/// What the assistant, the documents and the suggestions propose today (C1, stage 1): which questions and which canonical text for each
/// type. The expected values are literals on purpose: a change of behaviour fails here.
/// </summary>
public sealed class FormProposalGoldenTests
{
    private static Guid Id(int value) => Guid.Parse($"00000000-0000-7000-8000-{value:x12}");
    private static readonly Dictionary<string, string> Label = new() { ["es"] = "Pregunta" };
    private static readonly Guid OptionA = Id(100), Catalog = Id(200), Item = Id(201);

    private static CanonicalFormField Field(int id, string type, int? maxLength = null, bool required = false,
        FormQuestionSource? source = null, FormRowSettings? rows = null, bool? repeated = null, FormCalculation? calculation = null,
        FormShowWhen? showWhen = null) => new(Id(id), $"q{id}", type, Label, null, required, maxLength,
            type is "choice" or "multiChoice" && source is null ? [new CanonicalFormChoice(OptionA, Label)] : null, source,
            type is "photo" or "document" ? new(0, 1) : null, type == "multiChoice" ? new(0, 1) : null, rows, repeated, calculation, showWhen);

    // The whole zoo: the six types that are proposed, then every exclusion.
    private static FormVersionSchema Schema() => new(1,
    [
        Field(1, "shortText", 10), Field(2, "longText", 100), Field(3, "decimal"), Field(4, "date"), Field(5, "boolean"),
        Field(6, "choice"), Field(7, "choice", source: new FormQuestionSource(Catalog)),
        Field(8, "multiChoice"), Field(9, "location"), Field(10, "photo"), Field(11, "document"),
        Field(12, "group", rows: new(0, 2)), Field(13, "shortText", 10, repeated: true),
        Field(14, "choice", source: new FormQuestionSource(Catalog, GroupBy: Id(300))),
        Field(15, "decimal", calculation: new(FormCalculation.Multiply, [Id(3), Id(3)])),
        Field(16, "shortText", 10, showWhen: new(Id(5), ["true"])),
    ]);

    private static readonly string[] Proposed = ["q1", "q2", "q3", "q4", "q5", "q6", "q7"];

    [Fact]
    public void The_assistant_proposes_these_questions()
    {
        var row = new FormAssistantCandidateRow(Id(400), Id(401), 1, "FORM", """{"es":"Formulario"}""", """{"es":"Enviar"}""", "es", 16, 1,
            "Siempre", FormDraftPolicy.Serialize(Schema()));
        var prepared = new StructuredFormPreparationResponse([], []) { Culture = "es" };

        var candidate = FormAssistantCandidatePolicy.Project(row, prepared);

        Assert.Equal(Proposed, candidate.Value.Questions.Select(question => question.Key));
    }

    [Fact]
    public void Documents_read_these_questions() =>
        Assert.Equal(Proposed, FormDocumentFormPolicy.ReadQuestions(Schema()).Select(question => question.Key));

    public static TheoryData<string, string, string?> Canonical => new()
    {
        { "shortText", "diez", "diez" },
        { "shortText", "once caracteres", null },
        { "shortText", "", null },
        { "longText", "texto", "texto" },
        { "longText", "\ud800", null },
        { "decimal", "-007.500", "-7.5" },
        { "decimal", "+1.0", "1" },
        { "decimal", "1,5", null },
        { "decimal", "1e2", null },
        { "date", "2026-12-13", "2026-12-13" },
        { "date", "13/12/2026", null },
        { "boolean", "TRUE", "true" },
        { "boolean", "sí", null },
        { "choice", "00000000-0000-7000-8000-000000000064", "00000000-0000-7000-8000-000000000064" },
        { "choice", "00000000-0000-7000-8000-000000000999", null },
        { "choice", "Pregunta", null },
        { "multiChoice", "[]", null },
        { "location", """{"latitude":1,"longitude":1}""", null },
    };

    [Theory]
    [MemberData(nameof(Canonical))]
    public void A_documents_reading_takes_this_canonical_text(string type, string value, string? expected)
    {
        var question = new FormDocumentQuestion(Id(1), type, "Pregunta", false, type is "shortText" or "longText" ? 10 : null,
            type == "choice" ? [new FormAssistantChoice(OptionA, "A")] : [], null);

        var canonical = FormDocumentCapabilityCodec.Canonical(question, value);

        Assert.Equal(expected, canonical.IsSuccess ? canonical.Value : null);
    }

    [Theory]
    [InlineData("shortText", null, "shortText", null, true)]
    [InlineData("decimal", null, "decimal", null, true)]
    [InlineData("date", null, "date", null, true)]
    [InlineData("boolean", null, "boolean", null, true)]
    [InlineData("shortText", null, "longText", null, false)]
    [InlineData("multiChoice", null, "multiChoice", null, false)]
    [InlineData("location", null, "location", null, false)]
    [InlineData("photo", null, "photo", null, false)]
    [InlineData("group", null, "group", null, false)]
    [InlineData("choice", null, "choice", null, false)]
    public void A_suggestion_carries_over_only_equal_scalar_types(string source, string? sourceCatalog, string target, string? targetCatalog, bool can) =>
        Assert.Equal(can, FormSuggestionPolicy.CanMap(source, sourceCatalog is null ? null : Guid.Parse(sourceCatalog),
            target, targetCatalog is null ? null : Guid.Parse(targetCatalog)));

    [Fact]
    public void A_suggestion_carries_over_these_values_and_leaves_out_what_does_not_fit()
    {
        var source = new FormVersionSchema(1, [Field(1, "shortText", 100), Field(3, "decimal"), Field(5, "boolean"), Field(6, "choice", source: new FormQuestionSource(Catalog))]);
        var record = new FormRecordStoredRow(Id(500), Id(501), 7, Id(502), "FORM", Id(503), 1, "{}", FormDraftPolicy.Serialize(source),
            $$"""[{"fieldId":"{{Id(1)}}","value":"demasiado largo"},{"fieldId":"{{Id(3)}}","value":7.50},{"fieldId":"{{Id(5)}}","value":false},{"fieldId":"{{Id(6)}}","value":"{{Item}}"}]""",
            [], []);
        StructuredFormQuestion Target(int id, string type, int? max = null, Guid? catalog = null) =>
            new(Id(id), $"t{id}", type, Label, null, false, max, null, catalog);
        var suggestion = new FormSuggestion(Id(600), Id(601), "Always", null, true, [],
        [
            new(new("Field", Id(1)), Id(21)), new(new("Field", Id(3)), Id(22)), new(new("Field", Id(5)), Id(23)),
            new(new("Field", Id(6)), Id(24)), new(new("RecordNumber", null), Id(25)),
        ]);

        var mapped = FormSuggestionMappingPolicy.Map(suggestion, record,
            [Target(21, "shortText", 10), Target(22, "decimal"), Target(23, "boolean"), Target(24, "choice", catalog: Catalog), Target(25, "shortText", 20)],
            [new(Id(24), "t24", "Pregunta", Catalog, 1, "Manual", "Catálogo", [new(Item, "Uno", null)])]);

        Assert.Equal(["t22=7.5", "t23=false", $"t24={Item:D}", "t25=FORM-000007"], mapped.Select(pair => $"{pair.Key}={pair.Value}"));
    }
}
