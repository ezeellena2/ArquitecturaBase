using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

/// <summary>The same validator in its two modes (ADR 0037, point 5): each problem names its question, its item and its code.</summary>
public sealed class FormRecordAnswerCheckTests
{
    private static Guid Id(int value) => Guid.Parse($"00000000-0000-7000-8000-{value:x12}");
    private static string Key(int value) => $"field_{Id(value):N}";

    private static readonly Guid Name = Id(1), Number = Id(2), Flag = Id(3), Hidden = Id(4), Total = Id(5), Account = Id(6), Block = Id(7),
        Quantity = Id(8);

    private static readonly Dictionary<string, string> Label = new() { ["es"] = "Pregunta" };
    private static readonly FormRecordAnswerFailure[] None = [];

    private static CanonicalFormField Field(int id, string type, bool required = false, FormRowSettings? rows = null, bool? repeated = null,
        FormCalculation? calculation = null, FormShowWhen? showWhen = null, string? validation = null) =>
        new(Id(id), Key(id), type, Label, null, required, type == "shortText" ? 40 : null, null, Rows: rows, Repeated: repeated,
            Calculation: calculation, ShowWhen: showWhen, Validation: validation);

    private static readonly FormVersionSchema Schema = new(1,
    [
        Field(1, "shortText", required: true),
        Field(2, "decimal"),
        Field(3, "boolean"),
        Field(4, "shortText", showWhen: new(Flag, ["true"])),
        Field(5, "decimal", calculation: new(FormCalculation.Multiply, [Number, Number])),
        Field(6, "shortText", validation: FormQuestionValidation.TaxId),
        Field(7, "group", required: true, rows: new(1, 2)),
        Field(8, "decimal", required: true, repeated: true),
    ]);

    private static FormRecordAnswerCheck Check(FormAnswerCheckMode mode, params (int Question, string Value)[] answers) =>
        FormRecordAnswerPolicy.Check(Schema, answers.ToDictionary(answer => Key(answer.Question), answer => answer.Value), [], mode);

    private static FormRecordAnswerFailure Invalid(Guid field, int? row = null) => new(FormRecordErrors.InvalidResponse, field, row);

    private static string Items(params string?[] quantities) =>
        "[" + string.Join(",", quantities.Select(quantity => quantity is null ? "{}" : $"{{\"{Key(8)}\":\"{quantity}\"}}")) + "]";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_complete_answer_has_no_problems(bool proposal)
    {
        var mode = proposal ? FormAnswerCheckMode.Proposal : FormAnswerCheckMode.Capture;
        var check = Check(mode, (1, "a"), (2, "3"), (6, "20123456786"), (7, Items("1", "2")));

        Assert.Equal(None, check.Problems);
        Assert.Equal([Name, Number, Total, Account, Block], check.Answers.Select(answer => answer.FieldId));
    }

    [Fact]
    public void What_is_required_and_missing_is_a_problem_only_for_the_capture()
    {
        var capture = Check(FormAnswerCheckMode.Capture);
        var proposal = Check(FormAnswerCheckMode.Proposal);
        var items = Check(FormAnswerCheckMode.Capture, (1, "a"), (7, Items(null, "1")));
        var partial = Check(FormAnswerCheckMode.Proposal, (7, Items(null, "1")));

        Assert.Equal([Invalid(Name), Invalid(Block)], capture.Problems);
        Assert.Equal(None, proposal.Problems);
        Assert.Equal([Invalid(Quantity, 0)], items.Problems);
        Assert.Equal(None, partial.Problems);
        Assert.Equal([0, 1], Assert.Single(partial.Answers).Rows!.Select(row => row.Count));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void What_is_invalid_stays_out_and_names_its_question_and_item(bool proposal)
    {
        var mode = proposal ? FormAnswerCheckMode.Proposal : FormAnswerCheckMode.Capture;
        var check = Check(mode, (1, "a"), (2, "3,5"), (7, Items("1", "x")));

        Assert.Equal([Invalid(Number), Invalid(Quantity, 1)], check.Problems);
        Assert.DoesNotContain(check.Answers, answer => answer.FieldId == Number);
        Assert.Equal([1, 0], check.Answers.Single(answer => answer.FieldId == Block).Rows!.Select(row => row.Count));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_hidden_answer_a_supplied_calculation_and_an_unknown_key_are_problems(bool proposal)
    {
        var mode = proposal ? FormAnswerCheckMode.Proposal : FormAnswerCheckMode.Capture;
        var answers = new Dictionary<string, string> { [Key(1)] = "a", [Key(4)] = "x", [Key(5)] = "1", ["nope"] = "1", [Key(7)] = Items("1") };

        var check = FormRecordAnswerPolicy.Check(Schema, answers, [], mode);

        Assert.Equal([Invalid(Guid.Empty), Invalid(Hidden), Invalid(Total)], check.Problems);
    }

    [Fact]
    public void A_block_with_too_many_items_keeps_the_first_ones_only_in_a_proposal()
    {
        var capture = Check(FormAnswerCheckMode.Capture, (1, "a"), (7, Items("1", "2", "3")));
        var proposal = Check(FormAnswerCheckMode.Proposal, (1, "a"), (7, Items("1", "2", "3")));

        Assert.Equal([Invalid(Block)], capture.Problems);
        Assert.DoesNotContain(capture.Answers, answer => answer.FieldId == Block);
        Assert.Equal([Invalid(Block)], proposal.Problems);
        Assert.Equal(2, proposal.Answers.Single(answer => answer.FieldId == Block).Rows!.Count);
    }

    [Fact]
    public void A_proposal_takes_fewer_items_than_the_minimum()
    {
        var check = Check(FormAnswerCheckMode.Proposal, (7, "[]"));

        Assert.Equal(None, check.Problems);
        Assert.Empty(Assert.Single(check.Answers).Rows!);
    }

    [Theory]
    [InlineData("1", "2")]
    [InlineData("1", "2", "3")]
    public void A_question_repeated_inside_an_item_stays_out_of_it_with_one_problem(params string[] quantities)
    {
        var item = "[{" + string.Join(",", quantities.Select(quantity => $"\"{Key(8)}\":\"{quantity}\"")) + "}]";

        foreach (var mode in new[] { FormAnswerCheckMode.Capture, FormAnswerCheckMode.Proposal })
        {
            var check = Check(mode, (1, "a"), (7, item));

            Assert.Equal([Invalid(Quantity, 0)], check.Problems);
            Assert.Empty(Assert.Single(check.Answers.Single(answer => answer.FieldId == Block).Rows!));
        }
    }

    [Fact]
    public void Problems_come_in_the_order_of_the_version_and_of_the_items()
    {
        var check = Check(FormAnswerCheckMode.Proposal, (1, "a"), (2, "3,5"), (6, "20123456787"), (7, Items("1", "x")));

        Assert.Equal([Invalid(Number), new(FormRecordErrors.TaxIdInvalid, Account, null), Invalid(Quantity, 1)], check.Problems);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[")]
    public void A_block_that_is_not_an_array_has_no_items(string raw) =>
        Assert.Equal([Invalid(Block)], Check(FormAnswerCheckMode.Proposal, (7, raw)).Problems);

    [Fact]
    public void A_fixed_validation_keeps_the_answer_in_the_capture_and_leaves_it_out_of_a_proposal()
    {
        var capture = Check(FormAnswerCheckMode.Capture, (1, "a"), (6, "20123456787"), (7, Items("1")));
        var proposal = Check(FormAnswerCheckMode.Proposal, (1, "a"), (6, "20123456787"), (7, Items("1")));
        var failure = new FormRecordAnswerFailure(FormRecordErrors.TaxIdInvalid, Account, null);

        Assert.Equal([failure], capture.Problems);
        Assert.Contains(capture.Answers, answer => answer.FieldId == Account);
        Assert.Equal([failure], proposal.Problems);
        Assert.DoesNotContain(proposal.Answers, answer => answer.FieldId == Account);
    }
}
