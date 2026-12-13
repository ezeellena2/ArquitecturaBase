using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using System.Globalization;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormDecimalAnswerType : FormAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.Number;
    public override string Type => "decimal";
    public override bool IsScalar => true;

    protected override Result<string> NormalizeValue(StructuredFormQuestion question, string value,
        IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        TryRead(value, out var number) ? Format(number) : FormRecordErrors.InvalidResponse;

    /// <summary>A number with invariant digits that a decimal keeps exactly.</summary>
    private static bool TryRead(string value, out decimal number) =>
        decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out number)
        && Canonical(value) == Canonical(Format(number));

    private static string Format(decimal number) => number.ToString("0.############################", CultureInfo.InvariantCulture);

    /// <summary>A written number without leading or trailing zeros, to compare two texts of the same number.</summary>
    internal static string Canonical(string value)
    {
        var negative = value[0] == '-';
        var unsigned = value.TrimStart('-', '+');
        var point = unsigned.IndexOf('.');
        var integer = (point < 0 ? unsigned : unsigned[..point]).TrimStart('0');
        var fraction = (point < 0 ? "" : unsigned[(point + 1)..]).TrimEnd('0');
        var normalized = (integer.Length == 0 ? "0" : integer) + (fraction.Length == 0 ? "" : "." + fraction);
        return negative && normalized != "0" ? "-" + normalized : normalized;
    }

    public override Result<FormRecordAnswer> Answer(CanonicalFormField question, string raw,
        IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        TryRead(raw, out var number)
            ? new FormRecordAnswer(question.FieldId, Type, null, number, null, null, null) : FormRecordErrors.InvalidResponse;
}
