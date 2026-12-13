using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerProposals;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

public sealed class FormProposabilityPolicyTests
{
    private static readonly Dictionary<string, string> Label = new() { ["es"] = "Pregunta" };

    private static CanonicalFormField Field(string type = "shortText", int? maxLength = 10, bool? repeated = null, Guid? groupBy = null,
        bool conditional = false, bool calculated = false) => new(Guid.CreateVersion7(), "field", type, Label, null, false, maxLength, null,
            groupBy is null ? null : new FormQuestionSource(Guid.CreateVersion7(), GroupBy: groupBy), Repeated: repeated,
            Calculation: calculated ? new(FormCalculation.Sum, [Guid.CreateVersion7()]) : null,
            ShowWhen: conditional ? new(Guid.CreateVersion7(), ["true"]) : null);

    [Fact]
    public void A_plain_scalar_question_is_proposed() => Assert.Null(FormProposabilityPolicy.Exclusion(Field()));

    [Fact]
    public void A_text_without_a_limit_is_not_proposed()
    {
        var text = Field("longText", null);

        Assert.Equal(FormProposalErrors.TextWithoutLimit, FormProposabilityPolicy.Exclusion(text));
        Assert.Empty(FormProposabilityPolicy.Proposable(new FormVersionSchema(1, [text])));
    }

    [Fact]
    public void Each_rule_says_why()
    {
        Assert.Equal(FormProposalErrors.TypeNotProposable, FormProposabilityPolicy.Exclusion(Field("location", null)));
        Assert.Equal(FormProposalErrors.TextWithoutLimit, FormProposabilityPolicy.Exclusion(Field(maxLength: null)));
        Assert.Equal(FormProposalErrors.InBlock, FormProposabilityPolicy.Exclusion(Field(repeated: true)));
        Assert.Equal(FormProposalErrors.ChoosesFirst, FormProposabilityPolicy.Exclusion(Field("choice", null, groupBy: Guid.CreateVersion7())));
        Assert.Equal(FormProposalErrors.Conditional, FormProposabilityPolicy.Exclusion(Field(conditional: true)));
        Assert.Equal(FormProposalErrors.Calculated, FormProposabilityPolicy.Exclusion(Field("decimal", null, calculated: true)));
    }

    [Fact]
    public void The_type_goes_first_and_then_the_block_the_choice_the_condition_and_the_calculation()
    {
        var everything = Field("location", null, true, Guid.CreateVersion7(), true, true);
        Assert.Equal(FormProposalErrors.TypeNotProposable, FormProposabilityPolicy.Exclusion(everything));
        var scalar = Field("decimal", null, true, Guid.CreateVersion7(), true, true);
        Assert.Equal(FormProposalErrors.InBlock, FormProposabilityPolicy.Exclusion(scalar));
        Assert.Equal(FormProposalErrors.ChoosesFirst, FormProposabilityPolicy.Exclusion(scalar with { Repeated = null }));
        Assert.Equal(FormProposalErrors.Conditional, FormProposabilityPolicy.Exclusion(scalar with { Repeated = null, Source = null }));
    }

    [Fact]
    public void Only_the_questions_without_an_exclusion_are_proposed_in_their_order()
    {
        var first = Field(); var second = Field("date", null);
        var schema = new FormVersionSchema(1, [first, Field(repeated: true), second, Field("photo", null)]);

        Assert.Equal([first, second], FormProposabilityPolicy.Proposable(schema));
    }
}
