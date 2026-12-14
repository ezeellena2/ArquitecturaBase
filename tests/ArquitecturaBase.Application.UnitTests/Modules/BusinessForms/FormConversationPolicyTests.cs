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
