using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

// CC-D2 and regla 7 (AB-338): what a form loads by chatting. Nothing is skipped: the question that does not load says why.
public sealed class FormConversationPolicyTests
{
    [Fact]
    public void The_first_delivery_loads_conversing()
    {
        var fields = new[]
        {
            Question("shortText"), Question("longText"), Question("decimal"), Question("date"), Question("boolean"), Question("choice"),
            Question("choice") with { Source = new(Guid.CreateVersion7(), [new(Guid.CreateVersion7(), "x")]) },
            Question("photo") with { Files = new(0, 3, "cameraOrGallery") }, Question("document") with { Files = new(1, 1) },
            Question("decimal") with { Calculation = new("sum", [Guid.CreateVersion7()]) },
            Question("shortText") with { ShowWhen = new(Guid.CreateVersion7(), ["true"]) },
        };

        Assert.Empty(FormConversationPolicy.Problems(Form(fields)));
    }

    [Theory]
    [InlineData("multiChoice", "Forms.Conversation.MultipleChoice")]
    [InlineData("location", "Forms.Conversation.Location")]
    [InlineData("group", "Forms.Conversation.Rows")]
    [InlineData("dependent", "Forms.Conversation.DependentList")]
    [InlineData("chooseFirst", "Forms.Conversation.ChooseFirst")]
    [InlineData("camera", "Forms.Conversation.CameraOnly")]
    public void The_rest_says_why_it_does_not_load(string kind, string code)
    {
        var field = kind switch
        {
            "dependent" => Question("choice") with { Source = new(Guid.CreateVersion7(), [new(Guid.CreateVersion7(), QuestionId: Guid.CreateVersion7())]) },
            "chooseFirst" => Question("choice") with { Source = new(Guid.CreateVersion7(), GroupBy: Guid.CreateVersion7()) },
            "camera" => Question("photo") with { Files = new(0, 1, "camera") },
            _ => Question(kind),
        };

        var problem = Assert.Single(FormConversationPolicy.Problems(Form([field])));

        Assert.Equal((field.FieldId, code, "draft.fields[0]"), (problem.FieldId, problem.Error.Code, problem.Path));
    }

    [Fact]
    public void A_block_is_named_once_and_its_questions_are_not()
    {
        var block = Question("group");
        var repeated = Question("shortText") with { Repeated = true };

        var problem = Assert.Single(FormConversationPolicy.Problems(Form([block, repeated])));

        Assert.Equal(block.FieldId, problem.FieldId);
    }

    [Fact]
    public void A_filled_form_over_sixteen_kib_names_its_heaviest_questions()
    {
        var light = Question("shortText") with { MaxLength = 80 };
        var heavy = Question("longText") with { MaxLength = 2000 };
        var heavier = Question("longText") with { MaxLength = 4000 };

        var problems = FormConversationPolicy.Problems(Form([light, heavy, heavier]));

        // Each character may take six bytes of the JSON the engine writes: the two long texts alone pass the limit, the widest first.
        Assert.Equal([heavier.FieldId], problems.Select(problem => problem.FieldId));
        Assert.All(problems, problem => Assert.Equal("Forms.Conversation.ReadingTooLarge", problem.Error.Code));
    }

    [Fact]
    public void Lowering_the_widest_text_makes_it_fit()
    {
        Assert.Empty(FormConversationPolicy.Problems(Form([Question("longText") with { MaxLength = 2000 }])));
        Assert.NotEmpty(FormConversationPolicy.Problems(Form([Question("longText") with { MaxLength = 3000 }])));
    }

    // Regla 7: the reading a load is made of, filled to its worst with its envelope, as the engine writes it: 16 KiB fits, a byte more
    // does not. The same builder makes the measure and, in E4, the reading.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    public void The_worst_reading_fits_exactly_at_sixteen_kib(int extra, bool fits)
    {
        var options = new CanonicalFormChoice[] { new(Guid.CreateVersion7(), Both(new string('é', 160), new string('é', 160))) };
        var choice = Question("choice") with { Options = options, Label = Both("Opción", "Option") };
        var photo = Question("photo") with { Files = new(0, 3, "cameraOrGallery"), Label = Both("Foto", "Photo") };
        var text = Question("longText") with { MaxLength = 1500, Label = Both("Ñandú", "A much longer question label in the other language") };
        var fields = new[] { choice, photo, text };
        var base_ = Measure(Bilingual(fields), "en");
        var padded = text with { Label = Both("Ñandú", text.Label["en"] + new string('a', 16384 - base_ + extra)) };
        var form = Bilingual([choice, photo, padded]);

        Assert.True(Measure(form, "en") > Measure(form, "es"));
        Assert.Equal(16384 + extra, Measure(form, "en"));
        Assert.Equal(fits, FormConversationPolicy.Problems(form).Count == 0);
    }

    [Fact]
    public void The_reading_bounds_the_titles_of_options_and_the_names_of_files_and_keeps_the_answers_whole()
    {
        var option = new CanonicalFormChoice(Guid.CreateVersion7(), new Dictionary<string, string> { ["es"] = new string('a', 160) });
        var choice = Question("choice") with { Options = [option] };
        var photo = Question("photo");
        var text = Question("longText") with { MaxLength = 500 };

        var reading = FormConversationReadingPolicy.Build(Form([choice, photo, text]), "es", new Dictionary<Guid, StructuredConversationAnswer>
        {
            [choice.FieldId] = new(option.ChoiceId.ToString("D"), new string('b', 160), null),
            [photo.FieldId] = new(null, null, [new string('c', 255), new string('d', 24) + "\U0001F600"]),
            [text.FieldId] = new(new string('e', 500), null, null),
        });

        Assert.Equal(30, reading.Questions[0].Options![0].Label["es"].Length);
        Assert.Equal(30, reading.Questions[0].Title!.Length);
        // A name is cut to what the measure assumes, never in the middle of a character.
        Assert.Equal([new string('c', 25), new string('d', 24)], reading.Questions[1].Files);
        Assert.Equal(500, reading.Questions[2].Value!.Length);
    }

    private static readonly System.Text.Json.JsonSerializerOptions Web = new(System.Text.Json.JsonSerializerDefaults.Web);

    // The same envelope and options the engine writes a capability read with.
    private static int Measure(FormDefinitionResponse form, string culture) => System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(
        new { state = "read", payload = FormConversationReadingPolicy.Worst(form, culture) }, Web).Length;

    private static Dictionary<string, string> Both(string es, string en) => new() { ["es"] = es, ["en"] = en };

    private static FormDefinitionResponse Bilingual(IReadOnlyList<CanonicalFormField> fields) => new(Guid.CreateVersion7(),
        Both("Reporte", "Report"), "REP", false, 1, new FormDraftResponse(1, "es", Both("Enviar", "Submit"), fields));

    private static CanonicalFormField Question(string type)
    {
        var id = Guid.CreateVersion7();
        return new(id, "field_" + id.ToString("N"), type, new Dictionary<string, string> { ["es"] = "Pregunta" }, null, false,
            type is "shortText" or "longText" ? 80 : null, type is "choice" or "multiChoice" ? [new(Guid.CreateVersion7(), new Dictionary<string, string> { ["es"] = "A" })] : null,
            Files: type == "photo" ? new(0, 1, "cameraOrGallery") : type == "document" ? new(0, 1) : null,
            Rows: type == "group" ? new(0, 5) : null);
    }

    private static FormDefinitionResponse Form(IReadOnlyList<CanonicalFormField> fields) => new(Guid.CreateVersion7(),
        new Dictionary<string, string> { ["es"] = "Reporte" }, "REP", false, 1,
        new FormDraftResponse(1, "es", new Dictionary<string, string> { ["es"] = "Enviar" }, fields));
}
