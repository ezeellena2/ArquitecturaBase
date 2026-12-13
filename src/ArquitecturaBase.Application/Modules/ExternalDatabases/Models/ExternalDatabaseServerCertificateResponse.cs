using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

/// <summary>What the screen shows of a pinned certificate. The PEM stays on the server.</summary>
public sealed record ExternalDatabaseServerCertificateResponse(string Subject, string Thumbprint, DateTime NotAfterUtc)
{
    internal static ExternalDatabaseServerCertificateResponse From(ExternalDatabaseServerCertificate certificate) =>
        new(certificate.Subject, certificate.Thumbprint, certificate.NotAfterUtc);
}
