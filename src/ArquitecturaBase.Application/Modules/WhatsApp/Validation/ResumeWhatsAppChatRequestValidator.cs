using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Validation;

internal sealed class ResumeWhatsAppChatRequestValidator : AbstractValidator<ResumeWhatsAppChatRequest>
{
    public ResumeWhatsAppChatRequestValidator()
    {
        RuleFor(request => request.ContactId).Required();
        RuleFor(request => request.RequestId).Required();
        RuleFor(request => request.ConsentConfirmed).Equal(true).WithMessage(_ => WhatsAppTemplateValidationMessages.ConsentRequired);
        RuleFor(request => request.ExpectedTemplateRevision).Must(WhatsAppResumeTemplateReply.IsRevision)
            .WithMessage(_ => WhatsAppTemplateValidationMessages.RevisionInvalid);
    }
}
