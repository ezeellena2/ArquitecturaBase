using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ArquitecturaBase.Infrastructure.Persistence.Extensions;

internal static class AdvisoryLockExtensions
{
    // Sólo para sesiones dedicadas, sin pooling. Los locks de negocio siguen siendo transaccionales.
    internal static async Task TakeLeadershipAsync(this NpgsqlConnection connection, int worker, CancellationToken ct)
    {
        // Un SELECT bloqueado indefinidamente retiene backend_xmin e impide a VACUUM liberar versiones.
        // Una sola llamada mantiene la espera en el servidor. Sólo se renueva la transacción de quien
        // espera, sin consultar trabajo. El lock obtenido es de sesión y sobrevive al fin del bloque.
        var wait = string.Create(CultureInfo.InvariantCulture, $"""
            DO $leadership$
            BEGIN
                LOOP
                    SET LOCAL lock_timeout = '60s';
                    BEGIN
                        PERFORM pg_advisory_lock(185273099, {worker});
                        RETURN;
                    EXCEPTION WHEN lock_not_available THEN
                        NULL;
                    END;
                    COMMIT;
                END LOOP;
            END $leadership$;
            """);
        await using var command = new NpgsqlCommand(wait, connection) { CommandTimeout = 0 };
        await command.ExecuteNonQueryAsync(ct);
    }

    internal static async Task<long> RegisterReceiverAsync(this NpgsqlConnection connection, CancellationToken ct)
    {
        var sessionKey = BitConverter.ToInt64(Guid.NewGuid().ToByteArray());
        await using var command = new NpgsqlCommand("SELECT pg_advisory_lock($1)", connection);
        command.Parameters.AddWithValue(sessionKey);
        await command.ExecuteNonQueryAsync(ct);
        return sessionKey;
    }

    // SQL congelado de AddDispatchOutbox. El lock se libera al terminar la transacción de recuperación.
    internal static string ReceiverAvailableExpression(bool record) => record
        ? "pg_try_advisory_xact_lock(entry.owner_session)"
        : "pg_try_advisory_xact_lock(owner_session)";

    /// <summary>
    /// El mismo lock que <see cref="AcquireAdvisoryLocksAsync"/>, como sentencia de una migración, que corre en su propia
    /// transacción y lo suelta al confirmar. Recibe el número que da hashtextextended(clave, 0): una migración no nombra la
    /// clave de un módulo, y la prueba de esa migración compara el número con la clave.
    /// </summary>
    public static string TransactionLockStatement(long key) =>
        string.Create(CultureInfo.InvariantCulture, $"SELECT pg_advisory_xact_lock({key});");

    /// <summary>
    /// Toma un pg_advisory_xact_lock por clave (ver AdvisoryLockKeys). Dura lo que la transacción del caso de uso, que
    /// abre IUnitOfWork.ExecuteInTransactionAsync: este método no abre una propia, la exige. Las claves se toman ordenadas
    /// y sin repetir, así dos transacciones que piden las mismas claves en una llamada las piden en el mismo orden. Van
    /// como parámetro, así el log de un comando nunca muestra su valor.
    /// </summary>
    public static async Task AcquireAdvisoryLocksAsync(
        this DbContext dbContext,
        IEnumerable<string> keys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);

        // Antes de mirar las claves: un llamador sin transacción es un bug aunque esta vez no pida ninguna.
        dbContext.RequireTransaction();

        foreach (var key in keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            await dbContext.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
        }
    }

    /// <summary>
    /// Como <see cref="AcquireAdvisoryLocksAsync"/>, pero compartido: pg_advisory_xact_lock_shared. Para quien sólo lee lo que la
    /// clave protege: no espera a otro que la comparte, sólo a quien la tiene exclusiva para cambiarlo, y lo hace esperar (AB-360).
    /// </summary>
    public static async Task AcquireSharedAdvisoryLocksAsync(
        this DbContext dbContext,
        IEnumerable<string> keys,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(keys);
        dbContext.RequireTransaction();

        foreach (var key in keys.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            await dbContext.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock_shared(hashtextextended({key}, 0))", cancellationToken);
        }
    }

    /// <summary>
    /// Como <see cref="AcquireAdvisoryLocksAsync"/> con una sola clave, pero sin esperar: pg_try_advisory_xact_lock. True si
    /// lo tomó, y entonces dura lo que la transacción; false si otra transacción lo tiene. Para un trabajo de fondo que,
    /// si encuentra a otra copia en lo mismo, no tiene nada que hacer (N16).
    /// </summary>
    public static async Task<bool> TryAcquireAdvisoryLockAsync(
        this DbContext dbContext,
        string key,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        dbContext.RequireTransaction();

        var acquired = await dbContext.Database
            .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({key}, 0)) AS \"Value\"")
            .ToListAsync(cancellationToken);

        return acquired.Single();
    }
}
