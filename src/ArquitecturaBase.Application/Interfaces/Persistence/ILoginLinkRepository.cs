namespace ArquitecturaBase.Application.Interfaces.Persistence;

/// <summary>
/// El lock de una cuenta: pone en fila sus cambios de acceso y de número. Es el que usaban los enlaces de ingreso, retirados
/// el 2026-11-16 (B4), y conserva su nombre y su clave: una copia anterior de la Api toma el mismo durante un despliegue.
/// </summary>
public interface ILoginLinkRepository
{
    /// <summary>
    /// Pone en fila los cambios de acceso y de número de una misma cuenta. Exige la transacción de
    /// <see cref="IUnitOfWork.ExecuteInTransactionAsync{TResult}"/> y dura lo que ella; sin transacción lanza
    /// <see cref="InvalidOperationException"/>.
    /// </summary>
    Task LockAccountAsync(Guid userId, CancellationToken cancellationToken);
}
