using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormMultiChoiceAnswerType : FormAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.MultiChoice;
    public override string Type => "multiChoice";
}
