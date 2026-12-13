using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormShortTextAnswerType : FormTextAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.ShortText;
    public override string Type => "shortText";
}
