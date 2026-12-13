using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormLocationAnswerType : FormAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.Location;
    public override string Type => "location";

    // UB1-A: a point as an object.
    public override Result<FormRecordAnswer> Answer(CanonicalFormField question, string raw, IReadOnlyList<StructuredFormCatalogOffer> offers) =>
        FormLocationPolicy.Parse(raw) is { } location
            ? new FormRecordAnswer(question.FieldId, Type, null, null, null, null, null) { Location = location } : FormRecordErrors.InvalidResponse;
}
