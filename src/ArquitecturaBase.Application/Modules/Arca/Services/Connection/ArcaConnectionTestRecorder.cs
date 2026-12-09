using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Domain.Modules.Arca;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Arca.Services.Connection;

/// <summary>Guarda el resultado de la prueba sobre el certificado que sigue vigente en la conexión.</summary>
internal sealed class ArcaConnectionTestRecorder(IArcaConnectionRepository repository, ArcaServiceCatalogPolicy catalog,
    ArcaConnectionTicketCacheRevoker ticketCache, TimeProvider timeProvider)
{
    public async Task<Result> ExpireAsync(ArcaSigningCertificateRow tested, CancellationToken cancellationToken)
    {
        await repository.LockConnectionAsync(cancellationToken);
        if (await repository.GetConnectionAsync(cancellationToken) is not { } connection || connection.Id != tested.ConnectionId)
            return ArcaConnectionErrors.RevisionConflict;
        connection.CertificateExpired();
        return Result.Success();
    }

    public async Task<Result> RecordAsync(ArcaSigningCertificateRow tested, IReadOnlyList<string> testedServices, bool renewal, bool passed,
        List<ArcaTicketKeyRow> discarded, CancellationToken cancellationToken)
    {
        await repository.LockConnectionAsync(cancellationToken);
        // H15: another connection, or services that changed while the test ran, did not get this test.
        if (await repository.GetConnectionAsync(cancellationToken) is not { } connection || connection.Id != tested.ConnectionId
            || !connection.EnabledServices.SequenceEqual(testedServices, StringComparer.Ordinal))
            return ArcaConnectionErrors.RevisionConflict;
        var role = renewal ? ArcaCertificateRole.Pending : ArcaCertificateRole.Active;
        if (await repository.GetCertificateAsync(connection.Id, role, cancellationToken) is not { IsLoaded: true } certificate
            || certificate.Id != tested.CertificateId)
            return ArcaConnectionErrors.RevisionConflict;

        if (renewal)
        {
            // El viejo se va con sus tickets y el nuevo pasa a ser el activo.
            if (await repository.GetCertificateAsync(connection.Id, ArcaCertificateRole.Active, cancellationToken) is { } old)
            {
                discarded.AddRange(await ticketCache.ListAsync(connection.Id, old.Id, cancellationToken));
                repository.Remove(old);
            }
            certificate.Promote();
        }

        var complete = await catalog.FamiliesCompleteAsync(connection.Id, connection.EnabledServices, cancellationToken);
        connection.RecordTest(passed, complete, timeProvider.GetUtcNow().UtcDateTime);
        return Result.Success();
    }

    public Task InvalidateTicketsAsync(IReadOnlyList<ArcaTicketKeyRow> tickets) => ticketCache.InvalidateAsync(tickets);
}
