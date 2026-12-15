using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using FluentValidation;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Validation;
internal sealed class ListAiModelsRequestValidator : AbstractValidator<ListAiModelsRequest>
{
    public ListAiModelsRequestValidator()
    {
        RuleFor(x => x.Provider).IsInEnum().WithMessage(_ => ValidationMessages.AiProviderInvalid);
        // ADR 0046: the destination of the provider, normalized like the connection's.
        RuleFor(x => x.Endpoint).Must((x, endpoint) => AiProviderEndpoint.Normalize(x.Provider, endpoint).IsSuccess)
            .When(x => Enum.IsDefined(x.Provider))
            .WithMessage((x, endpoint) => ErrorMessages.Get(AiProviderEndpoint.Normalize(x.Provider, endpoint).Error.Code));
        RuleFor(x => x.ExpectedRevision).GreaterThanOrEqualTo(0).WithMessage(_ => ValidationMessages.AiRevisionInvalid);
        RuleFor(x => x.CredentialChange).Must(x => x is AiCredentialChange.Keep or AiCredentialChange.Replace)
            .WithMessage(_ => ValidationMessages.AiCredentialInvalid);
        RuleFor(x => x.ApiKey).Must((x, key) => x.CredentialChange == AiCredentialChange.Replace
            ? key is { Length: > 0 and <= 4096 } && key.All(c => c is >= '!' and <= '~') : key is null)
            .WithMessage(_ => ValidationMessages.AiCredentialInvalid);
    }
}
