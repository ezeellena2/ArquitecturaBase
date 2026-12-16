using System.Data.Common;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.LiveNotices;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Persistence;

/// <summary>
/// La única pieza que abre, confirma y deshace transacciones, y la única que guarda (lo verifica TransactionBoundaryTests).
/// La usan los casos de uso y el seed de arranque (DatabaseSeeder, la única excepción con nombre del ADR 0001).
/// UserManager y RoleManager siguen guardando en cada operación sobre este mismo contexto scoped (D1). Dentro de la transacción, EF le pone un savepoint a cada guardado: un choque con un
/// índice único deshace solo ese guardado y el caso de uso puede seguir, por ejemplo para dejar gastado el código. No
/// usa estrategia de reintentos, porque el trabajo encola correos y mensajes y no se puede volver a correr. Si alguna
/// vez se activa EnableRetryOnFailure, BeginTransactionAsync lanza, y no hay que "arreglarlo" envolviendo el trabajo en
/// la estrategia.
/// </summary>
internal sealed partial class UnitOfWork(
    ApplicationDbContext dbContext,
    MessageOutbox outbox,
    ILogger<UnitOfWork> logger,
    LiveNoticeOutbox? liveNotices = null) : IUnitOfWork
{
    private IDbContextTransaction? _transaction;

    public async Task<TResult> ExecuteInTransactionAsync<TResult>(
        Func<CancellationToken, Task<TResult>> work,
        CommitPolicy policy,
        CancellationToken cancellationToken)
        where TResult : Result
    {
        ArgumentNullException.ThrowIfNull(work);
        policy.ThrowIfUndefined();

        if (_transaction is not null)
        {
            throw new InvalidOperationException(
                "ExecuteInTransactionAsync does not nest: a use case has a single transaction boundary.");
        }

        if (dbContext.Database.CurrentTransaction is not null)
        {
            throw new InvalidOperationException(
                "A transaction that ExecuteInTransactionAsync did not open is still active in this scope.");
        }

        // READ COMMITTED, el nivel de Postgres. Lo que pone en fila son los locks, y lo que se lee después de un lock tiene
        // que ver lo que el otro acaba de confirmar (ConcurrencyStamp): por eso no se sube el aislamiento.
        var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        _transaction = transaction;
        liveNotices?.EnterTransaction();
        TResult result;

        try
        {
            result = await work(cancellationToken);

            if (!policy.Commits(result))
            {
                await RollbackAsync(transaction);
                return result;
            }

            // Lo que no se autoguardó adentro del trabajo (roles y claims en lote, códigos, enlaces, auditorías, contactos,
            // mensajes) baja acá en un único lote sin SAVEPOINT adicional: cualquier falla en este punto revierte la
            // transacción entera.
            var autoSavepoints = dbContext.Database.AutoSavepointsEnabled;
            dbContext.Database.AutoSavepointsEnabled = false;
            try
            {
                outbox.CaptureScheduleChanges();
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            finally
            {
                dbContext.Database.AutoSavepointsEnabled = autoSavepoints;
            }

            // ADR 0039: lo publicado se guarda en esta misma transacción, después del último guardado.
            await outbox.SaveAsync(transaction.GetDbTransaction(), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // Se deshace ahora y no al descartar el contexto: los locks se sueltan antes de que la excepción llegue a quien
            // llama, y quien reintenta en otro scope (el webhook de WhatsApp) no se queda esperando a este.
            await RollbackAsync(transaction);

            if (UniqueViolations.Translate(exception) is { } unique)
            {
                throw unique;
            }

            throw;
        }
        finally
        {
            _transaction = null;
            liveNotices?.ExitTransaction();
            await transaction.DisposeAsync();
        }

        // ADR 0039 y 0043: fuera del try, con el caso de uso ya confirmado: liberar lo publicado no lo deshace ni lo vuelve un error.
        if (liveNotices is not null)
        {
            await liveNotices.ReleaseAsync();
        }

        return result;
    }

    private async Task RollbackAsync(IDbContextTransaction transaction)
    {
        try
        {
            // Sin el token del pedido: aunque se haya cancelado, hay que soltar los locks.
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is DbException or InvalidOperationException)
        {
            // O se cortó la conexión, o un commit fallido ya cerró la transacción. En los dos casos Postgres la descarta
            // solo, y la excepción que importa es la del caso de uso.
            LogRollbackFailed(logger, exception.GetType().Name);
        }
        finally
        {
            // Lo que está seguido ya no coincide con la base, tampoco lo que Identity marcó como guardado. Así ningún
            // guardado posterior del mismo scope lo revive en autocommit.
            dbContext.ChangeTracker.Clear();

            // ADR 0039 y 0043: lo que se publicó en esta transacción no sale.
            outbox.Discard();
            liveNotices?.Discard();
        }
    }

    // Solo el tipo, sin mensaje ni valores: el test de privacidad del webhook corre en Trace.
    [LoggerMessage(Level = LogLevel.Warning,
        Message = "Rolling back a unit of work failed with {ExceptionType}; the transaction had already ended or the database discards it with the connection")]
    private static partial void LogRollbackFailed(ILogger logger, string exceptionType);
}
