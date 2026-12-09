using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Domain.Modules.Arca.Connection;

namespace ArquitecturaBase.Application.Modules.Arca.Services.Connection;

/// <summary>Captura las claves antes de cambiar la conexión y descarta esas entradas después del commit.</summary>
internal sealed class ArcaConnectionTicketCacheRevoker(IArcaConnectionReader reader, IArcaAccessTicketCache cache)
{
    public Task<IReadOnlyList<ArcaTicketKeyRow>> ListAsync(Guid connectionId, Guid? certificateId, CancellationToken cancellationToken) =>
        reader.ListTicketKeysAsync(connectionId, certificateId, cancellationToken);

    public Task InvalidateAsync(IEnumerable<ArcaTicketKeyRow> tickets) =>
        Task.WhenAll(tickets.Select(InvalidateAsync));

    private Task InvalidateAsync(ArcaTicketKeyRow ticket) =>
        cache.InvalidateAsync(ticket.CertificateId, ArcaServiceCode.Create(ticket.ServiceCode)!.Value);
}
