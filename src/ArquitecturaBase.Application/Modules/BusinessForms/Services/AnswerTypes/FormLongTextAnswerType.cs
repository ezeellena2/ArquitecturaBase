using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormLongTextAnswerType : FormTextAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.LongText;
    public override string Type => "longText";
}
