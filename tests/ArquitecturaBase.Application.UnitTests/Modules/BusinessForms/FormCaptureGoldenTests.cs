using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

/// <summary>
/// What a capture answers today for every type of question (C1, stage 1): the sealed values, what rejects the whole response and the
/// rejections that already name their question and item. The expected values are literals on purpose: a change of behaviour fails here.
/// </summary>
public sealed class FormCaptureGoldenTests
{
    private static readonly CancellationToken Ct = CancellationToken.None;

    private static Guid Id(int value) => Guid.Parse($"00000000-0000-7000-8000-{value:x12}");
    private static string Key(int value) => $"field_{Id(value):N}";

    private static readonly Guid ShortText = Id(1), LongText = Id(2), Number = Id(3), Day = Id(4), Flag = Id(5), Choice = Id(6),
        CatalogChoice = Id(7), Multiple = Id(8), Point = Id(9), Total = Id(10), Shown = Id(11), Photo = Id(12), Block = Id(13),
        Quantity = Id(14), Squared = Id(15), OptionA = Id(100), OptionB = Id(101), Catalog = Id(200), Item = Id(201);

    private static readonly Dictionary<string, string> Label = new() { ["es"] = "Pregunta" };

    private static CanonicalFormField Field(int id, string type, bool required = false, int? maxLength = null,
        IReadOnlyList<CanonicalFormChoice>? options = null, FormQuestionSource? source = null, FormFileSettings? files = null,
        FormSelectionSettings? selection = null, FormRowSettings? rows = null, bool? repeated = null, FormCalculation? calculation = null,
        FormShowWhen? showWhen = null) => new(Id(id), Key(id), type, Label, null, required, maxLength, options, source, files, selection,
            rows, repeated, calculation, showWhen);

    private static CanonicalFormChoice[] Choices() => [new(OptionA, Label), new(OptionB, Label)];

    private static FormVersionSchema Schema() => new(1,
    [
        Field(1, "shortText", required: true, maxLength: 10),
        Field(2, "longText", maxLength: 100),
        Field(3, "decimal"),
        Field(4, "date"),
        Field(5, "boolean"),
        Field(6, "choice", options: Choices()),
        Field(7, "choice", source: new FormQuestionSource(Catalog)),
        Field(8, "multiChoice", options: Choices(), selection: new(0, 2)),
        Field(9, "location"),
        Field(10, "decimal", calculation: new(FormCalculation.Multiply, [Number, Number])),
        Field(11, "shortText", maxLength: 10, showWhen: new(Flag, ["true"])),
        Field(12, "photo", files: new(0, 3, "camera")),
        Field(13, "group", rows: new(0, 2)),
        Field(14, "decimal", required: true, repeated: true),
        Field(15, "decimal", repeated: true, calculation: new(FormCalculation.Multiply, [Quantity, Quantity])),
    ]);

    private static StructuredFormCatalogOffer[] Offers() =>
        [new(CatalogChoice, Key(7), "Pregunta", Catalog, 1, "Manual", "Catálogo", [new(Item, "Uno", null)])];

    private static Dictionary<string, string> Full() => new()
    {
        [Key(1)] = "corto",
        [Key(2)] = "largo",
        [Key(3)] = "007.50",
        [Key(4)] = "2026-12-13",
        [Key(5)] = "True",
        [Key(6)] = OptionA.ToString("D").ToUpperInvariant(),
        [Key(7)] = Item.ToString("D"),
        [Key(8)] = $"[\"{OptionB:D}\",\"{OptionA:D}\"]",
        [Key(9)] = """{"latitude":-31.4,"longitude":-64.2,"accuracyMeters":12.6}""",
        [Key(11)] = "visible",
        [Key(13)] = $$"""[{"{{Key(14)}}":"2"},{"{{Key(14)}}":"3.5"}]""",
    };

    private static string? Values(Dictionary<string, string> answers) =>
        FormRecordAnswerPolicy.Normalize(Schema(), answers, Offers()) is { } captured
            ? FormDraftPolicy.Serialize(captured.Select(value => new { value.FieldId, value.Value }).ToArray()) : null;

    [Fact]
    public void Every_type_is_captured_with_these_values_in_the_order_of_the_questions()
    {
        const string expected =
            """[{"fieldId":"00000000-0000-7000-8000-000000000001","value":"corto"},{"fieldId":"00000000-0000-7000-8000-000000000002","value":"largo"},{"fieldId":"00000000-0000-7000-8000-000000000003","value":7.50},{"fieldId":"00000000-0000-7000-8000-000000000004","value":"2026-12-13"},{"fieldId":"00000000-0000-7000-8000-000000000005","value":true},{"fieldId":"00000000-0000-7000-8000-000000000006","value":"00000000-0000-7000-8000-000000000064"},{"fieldId":"00000000-0000-7000-8000-000000000007","value":"00000000-0000-7000-8000-0000000000c9"},{"fieldId":"00000000-0000-7000-8000-000000000008","value":["00000000-0000-7000-8000-000000000065","00000000-0000-7000-8000-000000000064"]},{"fieldId":"00000000-0000-7000-8000-000000000009","value":{"latitude":-31.4,"longitude":-64.2,"accuracyMeters":13}},{"fieldId":"00000000-0000-7000-8000-00000000000a","value":56.25},{"fieldId":"00000000-0000-7000-8000-00000000000b","value":"visible"},{"fieldId":"00000000-0000-7000-8000-00000000000d","value":[[{"fieldId":"00000000-0000-7000-8000-00000000000e","value":2},{"fieldId":"00000000-0000-7000-8000-00000000000f","value":4}],[{"fieldId":"00000000-0000-7000-8000-00000000000e","value":3.5},{"fieldId":"00000000-0000-7000-8000-00000000000f","value":12.25}]]}]""";

        Assert.Equal(expected, Values(Full()));
    }

    [Fact]
    public void An_optional_question_left_empty_or_hidden_is_not_an_answer()
    {
        var answers = new Dictionary<string, string>
        {
            [Key(1)] = "a", [Key(2)] = "", [Key(3)] = "", [Key(5)] = "false", [Key(6)] = "", [Key(9)] = "", [Key(11)] = "",
        };

        Assert.Equal("""[{"fieldId":"00000000-0000-7000-8000-000000000001","value":"a"},{"fieldId":"00000000-0000-7000-8000-000000000005","value":false}]""",
            Values(answers));
    }

    public static TheoryData<string, int, string?> Rejected => new()
    {
        { "missing required", 1, null },
        { "empty required", 1, "" },
        { "short text too long", 1, "12345678901" },
        { "long text with a lone surrogate", 2, "\ud800" },
        { "not a number", 3, "7,5" },
        { "exponent", 3, "1e2" },
        { "not a date", 4, "13/12/2026" },
        { "not a boolean", 5, "sí" },
        { "unknown own option", 6, "00000000-0000-7000-8000-000000000999" },
        { "option not offered", 7, "00000000-0000-7000-8000-000000000999" },
        { "option that is not an id", 7, "uno" },
        { "repeated choice", 8, "[\"00000000-0000-7000-8000-000000000064\",\"00000000-0000-7000-8000-000000000064\"]" },
        { "too many choices", 8, "[\"00000000-0000-7000-8000-000000000064\",\"00000000-0000-7000-8000-000000000065\",\"00000000-0000-7000-8000-000000000999\"]" },
        { "choices that are not an array", 8, "{}" },
        { "optional multiple choice sent as an empty text", 8, "" },
        { "latitude out of range", 9, """{"latitude":-91,"longitude":0}""" },
        { "supplied calculation", 10, "1" },
        { "block that is not an array", 13, "{}" },
        { "block that is not json", 13, "[" },
        { "too many items", 13, "[{},{},{}]" },
        { "item that is not an object", 13, "[1]" },
        { "item with a missing required", 13, "[{}]" },
        { "item with an unknown question", 13, """[{"nope":"1"}]""" },
        { "question of the block answered outside", 14, "1" },
    };

    [Theory]
    [MemberData(nameof(Rejected))]
    public void One_wrong_answer_rejects_the_whole_response(string reason, int question, string? raw)
    {
        var answers = Full();
        if (raw is null) answers.Remove(Key(question));
        else answers[Key(question)] = raw;

        Assert.True(Values(answers) is null, reason);
    }

    [Fact]
    public void A_hidden_answer_or_an_unknown_key_rejects_the_response()
    {
        var hidden = Full();
        hidden[Key(5)] = "false";
        Assert.Null(Values(hidden));

        var unknown = Full();
        unknown["nope"] = "1";
        Assert.Null(Values(unknown));
    }

    [Theory]
    [InlineData("taxId", "20123456787", "Forms.Record.TaxIdInvalid")]
    [InlineData("bankAccount", "2850590940090418135200", "Forms.Record.BankAccountInvalid")]
    public void A_fixed_validation_names_its_question_and_item(string validation, string value, string code)
    {
        var plain = Field(1, "shortText", maxLength: 40) with { Validation = validation };
        var block = Field(13, "group", rows: new(0, 3));
        var repeated = Field(14, "shortText", maxLength: 40, repeated: true) with { Validation = validation };
        var schema = new FormVersionSchema(1, [plain, block, repeated]);

        var loose = FormRecordAnswerPolicy.FindInvalid(schema,
            FormRecordAnswerPolicy.Normalize(schema, new Dictionary<string, string> { [Key(1)] = value }, [])!);
        var item = FormRecordAnswerPolicy.FindInvalid(schema,
            FormRecordAnswerPolicy.Normalize(schema, new Dictionary<string, string> { [Key(13)] = $$"""[{},{"{{Key(14)}}":"{{value}}"}]""" }, [])!);

        Assert.Equal((code, ShortText, (int?)null), (loose!.Error.Code, loose.FieldId, loose.Row));
        Assert.Equal((code, Quantity, (int?)1), (item!.Error.Code, item.FieldId, item.Row));
    }

    [Fact]
    public async Task A_file_that_fails_names_its_question()
    {
        var fixture = new BusinessFormCaptureFixture("photo", required: true);
        var fieldId = Guid.ParseExact(fixture.Key[6..], "N");
        var request = fixture.Request(new Dictionary<string, string>()) with
        {
            Files = [new(fieldId, 0, "123", "photo", "foto.png", "image/png", "bad", [1, 2, 3])],
        };

        var result = await fixture.Sink.CaptureAsync(request, Ct);

        Assert.Equal(("Rejected", "Files.Content.HashMismatch", (Guid?)fieldId, (int?)null),
            (result.State, result.ErrorCode, result.RejectedFieldId, result.RejectedRow));
    }

    [Fact]
    public async Task An_inactive_catalog_option_names_its_question_and_item()
    {
        var block = Field(13, "group", rows: new(1, 3));
        var item = Field(14, "choice", required: true, source: new FormQuestionSource(Catalog), repeated: true);
        var fixture = new BusinessFormCaptureFixture([block, item]);
        fixture.Repository.InactiveItems.Add(Item);
        var request = fixture.Request(new Dictionary<string, string> { [Key(13)] = $$"""[{"{{Key(14)}}":"{{Item:D}}"}]""" })
            with { Catalogs = [new(item.FieldId, item.Key, "Pregunta", Catalog, 1, "Manual", "Catálogo", [new(Item, "Uno", null)])] };

        var result = await fixture.Sink.CaptureAsync(request, Ct);

        Assert.Equal(("Rejected", FormRecordErrors.CatalogItemInactive.Code, (Guid?)Quantity, (int?)0),
            (result.State, result.ErrorCode, result.RejectedFieldId, result.RejectedRow));
    }
}
