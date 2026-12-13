using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services.AnswerTypes;

internal sealed class FormPhotoAnswerType : FormFileAnswerType
{
    public override FormQuestionType QuestionType => FormQuestionType.Photo;
    public override string Type => "photo";
}
