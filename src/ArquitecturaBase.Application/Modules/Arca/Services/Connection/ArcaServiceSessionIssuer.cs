using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Domain.Modules.Arca;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Arca.Services.Connection;

/// <summary>
/// Lo que una familia necesita de la conexión para llamar a un servicio fuera de la prueba, en nombre de la empresa: el
/// certificado activo y su ticket, y el error de cada respuesta que no está lista. Las familias lo usan; la conexión no
/// las conoce.
/// </summary>
internal sealed class ArcaServiceSessionIssuer(IArcaConnectionReader reader, IArcaAccessTicketProvider tickets, TimeProvider timeProvider)
{
    public async Task<Guid?> FindConnectionIdAsync(CancellationToken cancellationToken) => (await reader.FindIdentityAsync(cancellationToken))?.Id;

    public async Task<Result<Guid>> FindSignerConnectionAsync(CancellationToken cancellationToken)
    {
        if (await reader.FindSignerConnectionAsync(cancellationToken) is not { } connection)
            return ArcaConnectionErrors.NotConnected;
        if (!connection.CertificateLoaded) return ArcaConnectionErrors.CertificateNotLoaded;
        if (connection.CertificateNotAfterUtc <= timeProvider.GetUtcNow().UtcDateTime)
            return ArcaConnectionErrors.CertificateExpired;

        return connection.ConnectionId;
    }

    /// <summary>Una sesión para operar en nombre de la empresa: en modo delegación, el ticket tiene que incluirla (ADR 0027).</summary>
    public Task<Result<ArcaServiceSession>> OpenAsync(ArcaServiceCode service, CancellationToken cancellationToken) =>
        OpenAsync(service, onBehalfOfCompany: true, cancellationToken);

    /// <summary>
    /// Una sesión en nombre de quien firma, para una consulta que no representa a la empresa, como la constancia de un tercero:
    /// en modo delegación la hace la plataforma con su CUIT, sin delegarla (DG4). En el modo directo es la misma sesión.
    /// </summary>
    public Task<Result<ArcaServiceSession>> OpenAsSignerAsync(ArcaServiceCode service, CancellationToken cancellationToken) =>
        OpenAsync(service, onBehalfOfCompany: false, cancellationToken);

    /// <summary>Rechecks the connection from a read before issuing a ticket for that connection.</summary>
    public Task<Result<ArcaServiceSession>> OpenAsSignerAsync(ArcaServiceCode service, Guid expectedConnectionId, CancellationToken cancellationToken) =>
        OpenAsync(service, onBehalfOfCompany: false, cancellationToken, expectedConnectionId);

    /// <summary>
    /// H4: for a read that can wait (the tables of ARCA as catalogs), only a service the connection chose while it is active;
    /// otherwise it answers why without asking ARCA for a ticket that would not serve. A service just added waits for a passing
    /// test (B4).
    /// </summary>
    public async Task<Result<ArcaServiceSession>> OpenChosenAsync(ArcaServiceCode service, CancellationToken cancellationToken,
        Guid? expectedConnectionId = null)
    {
        if (await reader.FindSessionAsync(cancellationToken) is not { } connection) return ArcaConnectionErrors.NotConnected;
        if (expectedConnectionId is { } expected && expected != connection.Id) return ArcaConnectionErrors.RevisionConflict;
        if (!connection.EnabledServices.Contains(service.Value, StringComparer.Ordinal)) return ArcaConnectionErrors.ServiceNotChosen;
        if (connection.Status != ArcaConnectionStatus.Active) return ArcaConnectionErrors.NotActive;
        return connection.Certificate is { } certificate
            ? await IssueAsync(certificate, service, onBehalfOfCompany: true, cancellationToken)
            : ArcaConnectionErrors.CertificateNotLoaded;
    }

    private async Task<Result<ArcaServiceSession>> OpenAsync(ArcaServiceCode service, bool onBehalfOfCompany,
        CancellationToken cancellationToken, Guid? expectedConnectionId = null)
    {
        if (await reader.FindSigningCertificateAsync(ArcaCertificateRole.Active, cancellationToken) is not { } certificate)
            return await reader.FindIdentityAsync(cancellationToken) is null ? ArcaConnectionErrors.NotConnected : ArcaConnectionErrors.CertificateNotLoaded;
        if (expectedConnectionId is { } connectionId && certificate.ConnectionId != connectionId)
            return ArcaConnectionErrors.RevisionConflict;
        return await IssueAsync(certificate, service, onBehalfOfCompany, cancellationToken);
    }

    private async Task<Result<ArcaServiceSession>> IssueAsync(ArcaSigningCertificateRow certificate, ArcaServiceCode service,
        bool onBehalfOfCompany, CancellationToken cancellationToken)
    {
        // B4: an expired certificate does not ask ARCA for a ticket.
        if (certificate.NotAfterUtc <= timeProvider.GetUtcNow().UtcDateTime) return ArcaConnectionErrors.CertificateExpired;

        var reference = onBehalfOfCompany ? certificate.ToRef(new HashSet<string>(StringComparer.Ordinal) { service.Value }) : certificate.ToRef();
        var outcome = await tickets.GetAsync(reference, service, cancellationToken);
        return outcome is ArcaTicketOutcome.Ready ticket ? new ArcaServiceSession(reference, ticket) : Failure(outcome);
    }

    /// <summary>El error de una respuesta de un servicio que no está lista.</summary>
    public static Error Failure(ArcaServiceCheckStatus status) => status switch
    {
        ArcaServiceCheckStatus.NotAuthorized => ArcaConnectionErrors.ServiceNotAuthorized,
        ArcaServiceCheckStatus.NotDelegated => ArcaConnectionErrors.ServiceNotDelegated,
        ArcaServiceCheckStatus.ClockSkew => ArcaConnectionErrors.ClockSkew,
        ArcaServiceCheckStatus.Unavailable => ArcaConnectionErrors.Unavailable,
        _ => ArcaConnectionErrors.ServiceRejected,
    };

    private Error Failure(ArcaTicketOutcome outcome) => outcome switch
    {
        ArcaTicketOutcome.Blocked blocked => ArcaConnectionErrors.ServiceBlocked(
            Math.Max(1, (int)Math.Ceiling((blocked.UntilUtc - timeProvider.GetUtcNow().UtcDateTime).TotalSeconds))),
        ArcaTicketOutcome.NotAuthorized => ArcaConnectionErrors.ServiceNotAuthorized,
        ArcaTicketOutcome.NotDelegated => ArcaConnectionErrors.ServiceNotDelegated,
        ArcaTicketOutcome.ClockSkew => ArcaConnectionErrors.ClockSkew,
        _ => ArcaConnectionErrors.Unavailable,
    };
}
