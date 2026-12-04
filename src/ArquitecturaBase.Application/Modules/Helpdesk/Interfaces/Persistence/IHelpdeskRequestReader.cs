using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

/// <summary>Lecturas sin seguimiento de los pedidos; van siempre a la base, así ven lo que confirmó el worker.</summary>
public interface IHelpdeskRequestReader
{
    Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Una página de pedidos con la búsqueda, los filtros y el orden de <paramref name="request"/> (ya validados). Con
    /// <paramref name="requesterUserId"/>, sólo los de esa persona; con null, los de todos.
    /// </summary>
    Task<PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Hasta <paramref name="limit"/> pedidos sin recibir a los que les toca un intento (sin reserva) o cuya reserva venció
    /// a <paramref name="nowUtc"/>, el que espera hace más primero.
    /// </summary>
    Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken);

    /// <summary>Lo mismo que <see cref="ListDueIdsAsync"/> para las respuestas sin enviar.</summary>
    Task<IReadOnlyList<Guid>> ListDueReplyIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken);

    /// <summary>Si hay algún pedido o respuesta «No se pudo enviar»: lo mira el chequeo de <c>/health</c>, igual en todos los hosts.</summary>
    Task<bool> ExistsFailedAsync(CancellationToken cancellationToken);

    /// <summary>Las capturas del pedido con su archivo guardado, en su orden.</summary>
    Task<IReadOnlyList<HelpdeskAttachmentFileRow>> ListAttachmentFilesAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>El video del pedido con su archivo guardado, o null si el pedido no lleva video.</summary>
    Task<HelpdeskVideoFileRow?> FindVideoFileAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>El pedido entero para el detalle, sea de quien sea; null si no existe.</summary>
    Task<HelpdeskRequestDetailRow?> FindDetailAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>La captura de ese pedido con su archivo y de quién es el pedido; null si el pedido no la tiene.</summary>
    Task<HelpdeskCaptureFileRow?> FindCaptureAsync(Guid requestId, Guid fileId, CancellationToken cancellationToken);

    /// <summary>Lo necesario para consultar en Jira si el ticket de un pedido sigue existiendo.</summary>
    Task<HelpdeskRequestSyncTargetRow?> FindSyncTargetAsync(Guid requestId, CancellationToken cancellationToken);

    /// <summary>El pedido que ya creó la propuesta <paramref name="proposalId"/>, o null si todavía no existe.</summary>
    Task<HelpdeskProposalRequestRow?> FindByProposalIdAsync(Guid proposalId, CancellationToken cancellationToken);

    /// <summary>Hasta <paramref name="limit"/> fechas de creación posteriores a <paramref name="sinceExclusiveUtc"/> de la persona, de la más reciente a la más vieja.</summary>
    Task<IReadOnlyList<DateTime>> ListRecentCreationTimesAsync(Guid requesterUserId, DateTime sinceExclusiveUtc, int limit, CancellationToken cancellationToken);

    /// <summary>Hasta <paramref name="limit"/> pedidos abiertos de la instalación parecidos a <paramref name="terms"/> (prefijos ASCII), el más parecido primero.</summary>
    Task<IReadOnlyList<HelpdeskSimilarRequestRow>> ListSimilarAsync(IReadOnlyList<string> terms, int limit, CancellationToken cancellationToken);
}
