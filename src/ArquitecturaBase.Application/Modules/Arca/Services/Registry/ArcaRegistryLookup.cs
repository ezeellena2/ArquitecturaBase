using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Registry;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Registry;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Registry;
using ArquitecturaBase.Application.Modules.Arca.Services.Connection;
using ArquitecturaBase.Domain.Modules.Arca;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Arca.Services.Registry;

internal sealed class ArcaRegistryLookup(ArcaServiceSessionIssuer access, IArcaRegistryClient client, IArcaRegistryQuota quota) : IArcaRegistryLookup
{
    private static readonly ArcaServiceCode Constancia = ArcaServiceCode.Create("ws_sr_constancia_inscripcion")!.Value;

    public async Task<Result<ArcaServiceReply<ArcaRegistryPerson>>> FindAsync(Guid connectionId, string cuit, bool isBackground,
        CancellationToken cancellationToken)
    {
        var session = await access.OpenAsSignerAsync(Constancia, connectionId, cancellationToken);
        if (session.IsFailure) return session.Error;
        cancellationToken.ThrowIfCancellationRequested();
        if (isBackground && quota.AdmitBackgroundLookup() is { } retryAtUtc)
            return ArcaRegistryErrors.BackgroundQuotaReached(retryAtUtc);

        return await client.FindPersonAsync(session.Value.Certificate, session.Value.Ticket, cuit, cancellationToken);
    }
}
