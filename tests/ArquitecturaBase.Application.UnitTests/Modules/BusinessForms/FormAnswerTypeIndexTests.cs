using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerProposals;
using ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

public sealed class FormAnswerTypeIndexTests
{
    [Fact]
    public void There_is_one_handler_per_type_of_question() =>
        Assert.Equal(Enum.GetValues<FormQuestionType>().Order(), FormAnswerTypeIndex.All.Select(type => type.QuestionType).Order());

    // A payload read back may bring "type": null; its validation asks before rejecting it.
    [Fact]
    public void A_missing_type_has_no_handler()
    {
        Assert.Null(FormAnswerTypeIndex.Find(null));
        Assert.False(FormProposabilityPolicy.IsScalar(null));
    }

    [Fact]
    public void A_value_of_an_unknown_type_is_not_taken()
    {
        var question = new StructuredFormQuestion(Guid.CreateVersion7(), "field", "unknown", new Dictionary<string, string>(), null, true, null, null);

        Assert.Null(FormAnswerTypeIndex.Find("unknown"));
        Assert.Equal(FormRecordErrors.InvalidResponse, FormAnswerTypeIndex.Normalize(question, "x", []).Error);
    }
}
