using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormGroupAnswerType : FormAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.Group;
    public override string Type => "group";
}
