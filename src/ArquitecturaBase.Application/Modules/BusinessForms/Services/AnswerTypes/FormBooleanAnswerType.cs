using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormBooleanAnswerType : FormAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.Boolean;
    public override string Type => "boolean";
    public override bool IsScalar => true;

    protected override Result<string> NormalizeValue(StructuredFormQuestion question, string value,
        IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        bool.TryParse(value, out var boolean) ? boolean ? "true" : "false" : FormRecordErrors.InvalidResponse;
}
