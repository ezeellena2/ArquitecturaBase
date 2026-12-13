using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormDocumentFileAnswerType : FormFileAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.Document;
    public override string Type => "document";
}
