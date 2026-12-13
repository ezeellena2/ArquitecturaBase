using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormLocationAnswerType : FormAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.Location;
    public override string Type => "location";
}
