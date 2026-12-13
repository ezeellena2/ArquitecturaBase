using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using System.Globalization;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormDateAnswerType : FormAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.Date;
    public override string Type => "date";
    public override bool IsScalar => true;

    protected override Result<string> NormalizeValue(StructuredFormQuestion question, string value,
        IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        TryRead(value, out var date)
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : FormRecordErrors.InvalidResponse;

    public override Result<FormRecordAnswer> Answer(CanonicalFormField question, string raw,
        IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        TryRead(raw, out var date)
            ? new FormRecordAnswer(question.FieldId, Type, null, null, date, null, null) : FormRecordErrors.InvalidResponse;

    private static bool TryRead(string value, out DateOnly date) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date);
}
