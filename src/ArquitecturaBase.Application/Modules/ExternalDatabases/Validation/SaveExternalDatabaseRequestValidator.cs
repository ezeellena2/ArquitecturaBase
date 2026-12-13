using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Validation;

internal sealed class SaveExternalDatabaseRequestValidator : AbstractValidator<SaveExternalDatabaseRequest>
{
    public SaveExternalDatabaseRequestValidator()
    {
        RuleFor(request => request.Name).NotEmpty().WithMessage(_ => ValidationMessages.Required)
            .MaximumLength(120).WithMessage(_ => ValidationMessages.MaxLength);
        RuleFor(request => request.Code).NotEmpty().WithMessage(_ => ValidationMessages.Required)
            .MaximumLength(80).WithMessage(_ => ValidationMessages.MaxLength)
            .Must(code => code is not null && ExternalDatabaseConnection.IsValidCode(code.Trim()))
            .WithMessage(_ => ExternalDatabasesText.Get("CodeInvalid"));
        RuleFor(request => request.Host).NotEmpty().WithMessage(_ => ValidationMessages.Required)
            .MaximumLength(253).WithMessage(_ => ValidationMessages.MaxLength)
            .Must(host => host is not null && ExternalDatabaseConnection.IsValidHost(host.Trim()))
            .WithMessage(_ => ExternalDatabasesText.Get("HostInvalid"));
        RuleFor(request => request.Port).InclusiveBetween(1, 65535)
            .WithMessage(_ => ExternalDatabasesText.Get("PortInvalid"));
        RuleFor(request => request.DatabaseName).NotEmpty().WithMessage(_ => ValidationMessages.Required)
            .MaximumLength(128).WithMessage(_ => ValidationMessages.MaxLength);
        RuleFor(request => request.SqlUserName).NotEmpty().WithMessage(_ => ValidationMessages.Required)
            .MaximumLength(128).WithMessage(_ => ValidationMessages.MaxLength);
        RuleFor(request => request.Password).NotEmpty().WithMessage(_ => ValidationMessages.Required)
            .When(request => request.Id is null);
        RuleFor(request => request.Password).MaximumLength(128).WithMessage(_ => ValidationMessages.MaxLength);
        RuleFor(request => request.TlsMode).IsInEnum().WithMessage(_ => ExternalDatabasesText.Get("TlsModeInvalid"))
            .Must((request, mode) => mode != ExternalDatabaseTlsMode.PinnedServerCertificate ||
                (request.Host?.Trim() == "127.0.0.1" && string.IsNullOrWhiteSpace(request.HostNameInCertificate)))
            .WithMessage(_ => ExternalDatabasesText.Get("TunnelCertificateInvalid"));
        RuleFor(request => request.HostNameInCertificate)
            .Must(certificateName => string.IsNullOrWhiteSpace(certificateName) || ExternalDatabaseConnection.IsValidHost(certificateName.Trim()))
            .WithMessage(_ => ExternalDatabasesText.Get("CertificateInvalid"));
        // The file is read by the service. Only the pinned mode uses a certificate.
        RuleFor(request => request.ServerCertificate).Empty()
            .WithMessage(_ => ExternalDatabasesText.Get("ServerCertificateNotPinned"))
            .When(request => request.TlsMode != ExternalDatabaseTlsMode.PinnedServerCertificate);
        RuleFor(request => request.CommandTimeoutSeconds).InclusiveBetween(3, 30)
            .WithMessage(_ => ExternalDatabasesText.Get("TimeoutInvalid"));
        RuleFor(request => request.ExpectedRevision).NotNull().WithMessage(_ => ValidationMessages.Required)
            .GreaterThan(0L).WithMessage(_ => ValidationMessages.SettingsRevisionInvalid)
            .When(request => request.Id is not null);
    }
}
