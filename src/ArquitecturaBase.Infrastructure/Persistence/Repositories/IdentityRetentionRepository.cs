using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Authentication;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Persistence.Repositories;

/// <summary>
/// N16: borra y limpia de a lotes, por el seguimiento de EF y el guardado del límite, sin ExecuteDelete ni ExecuteUpdate.
/// Ninguna de estas filas se modifica después de su plazo: un código vence en minutos, una invitación que no es la
/// última ya no la toca su entrega (vence en un día) y un ingreso no cambia.
/// </summary>
internal sealed class IdentityRetentionRepository(ApplicationDbContext dbContext) : IIdentityRetentionRepository
{
    public async Task<bool> ExistsOtherRunAsync(CancellationToken cancellationToken) =>
        !await dbContext.TryAcquireAdvisoryLockAsync(AdvisoryLockKeys.IdentityRetention, cancellationToken);

    // Sin índice por la fecha de creación a propósito: la retención deja la tabla en 30 días de códigos, y recorrerla una
    // vez por lote cuesta menos que mantener otro índice en cada pedido de un código.
    public async Task<int> RemoveLoginCodesAsync(DateTime createdBeforeUtc, int limit, CancellationToken cancellationToken)
    {
        var codes = await dbContext.LoginCodes
            .Where(code => code.CreatedAtUtc < createdBeforeUtc)
            .OrderBy(code => code.CreatedAtUtc)
            .ThenBy(code => code.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

        dbContext.LoginCodes.RemoveRange(codes);

        return codes.Count;
    }

    // La última de cada cuenta es la que muestra «Editar usuario» (UserInvitationReader.FindLatestAsync): la subconsulta la
    // busca con su mismo orden. EC-1: cubierto por IX_UserInvitations_SentAtUtc.
    public async Task<int> RemoveUserInvitationsAsync(DateTime sentBeforeUtc, int limit, CancellationToken cancellationToken)
    {
        var invitations = await dbContext.UserInvitations
            .Where(invitation => invitation.SentAtUtc < sentBeforeUtc
                && invitation.Id != dbContext.UserInvitations
                    .Where(latest => latest.UserId == invitation.UserId)
                    .OrderByDescending(latest => latest.SentAtUtc)
                    .ThenByDescending(latest => latest.Id)
                    .Select(latest => latest.Id)
                    .First())
            .OrderBy(invitation => invitation.SentAtUtc)
            .ThenBy(invitation => invitation.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);

        dbContext.UserInvitations.RemoveRange(invitations);

        return invitations.Count;
    }

    // Por IX_LoginAudits_OccurredAtUtc_RequestInfo, que tiene solo las filas que todavía guardan algo: las ya limpias no
    // se recorren en cada corrida. El filtro es el del índice (LoginAuditConfiguration): sin el identificador de los
    // fallidos, uno que ya quedó sin IP ni navegador no se volvería a visitar.
    public async Task<IReadOnlyList<LoginAudit>> ListLoginAuditsWithRequestInfoAsync(
        DateTime occurredBeforeUtc, int limit, CancellationToken cancellationToken) =>
        await dbContext.LoginAudits
            .Where(audit => audit.OccurredAtUtc < occurredBeforeUtc
                && (audit.IpAddress != null || audit.UserAgent != null || (!audit.Succeeded && audit.Identifier != null)))
            .OrderBy(audit => audit.OccurredAtUtc)
            .ThenBy(audit => audit.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
}
