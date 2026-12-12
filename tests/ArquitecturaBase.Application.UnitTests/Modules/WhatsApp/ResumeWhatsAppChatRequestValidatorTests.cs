using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Validation;
using ArquitecturaBase.Application.Resources;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp;

public sealed class ResumeWhatsAppChatRequestValidatorTests
{
    private static readonly string Revision = new('a', 64);

    [Fact]
    public async Task A_complete_resume_request_is_valid()
    {
        var result = await Validate(new(Guid.NewGuid(), Guid.NewGuid(), true, Revision));

        Assert.True(result.IsValid);
    }

    [Fact]
    public async Task A_resume_without_consent_says_that_the_person_has_to_agree()
    {
        var result = await Validate(new(Guid.NewGuid(), Guid.NewGuid(), false, Revision));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(ResumeWhatsAppChatRequest.ConsentConfirmed), error.PropertyName);
        Assert.Equal(WhatsAppTemplateValidationMessages.ConsentRequired, error.ErrorMessage);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ABCDEF")]
    public async Task A_resume_with_an_invalid_revision_asks_to_review_the_template_again(string? revision)
    {
        var result = await Validate(new(Guid.NewGuid(), Guid.NewGuid(), true, revision));

        var error = Assert.Single(result.Errors);
        Assert.Equal(nameof(ResumeWhatsAppChatRequest.ExpectedTemplateRevision), error.PropertyName);
        Assert.Equal(WhatsAppTemplateValidationMessages.RevisionInvalid, error.ErrorMessage);
    }

    [Fact]
    public async Task A_resume_without_contact_or_request_ids_says_they_are_required()
    {
        var result = await Validate(new(Guid.Empty, Guid.Empty, true, Revision));

        Assert.Equal(2, result.Errors.Count);
        Assert.All(result.Errors, error => Assert.Equal(ValidationMessages.Required, error.ErrorMessage));
    }

    private static Task<FluentValidation.Results.ValidationResult> Validate(ResumeWhatsAppChatRequest request) =>
        new ResumeWhatsAppChatRequestValidator().ValidateAsync(request, TestContext.Current.CancellationToken);
}
