using ArquitecturaBase.Application.Models.Notifications;

namespace ArquitecturaBase.Application.Interfaces.Integrations.Notifications;

/// <summary>
/// Outbox transaccional de avisos en vivo (ADR 0043). Se usa únicamente dentro de una unidad de trabajo activa;
/// <c>UnitOfWork</c> descarta lo acumulado si deshace y lo libera recién después de confirmar.
/// </summary>
public interface ILiveNoticeOutbox
{
    void Publish(LiveNotice notice);

    /// <summary>
    /// Recarga permisos en las conexiones activas de <paramref name="userId"/> (o de todas las cuentas si es null)
    /// y les emite <see cref="SystemLiveNotices.Permissions"/> después del commit.
    /// </summary>
    void NotifyPermissionsChanged(Guid? userId = null);

    /// <summary>Cierra todas las conexiones activas de la cuenta después del commit (baja, desactivación o cierre de sesiones).</summary>
    void DisconnectUser(Guid userId);
}
