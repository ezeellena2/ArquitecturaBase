using ArquitecturaBase.Api.IntegrationTests.Support;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

[Collection(ApiTestGroup.Name)]
public sealed class DispatchReceiptTests(ApiFactory factory)
{
    [Fact]
    public async Task A_dead_session_releases_the_last_message_immediately_and_cannot_complete_the_new_owners_work()
    {
        var ct = TestContext.Current.CancellationToken;
        var db = factory.NewDatabaseConnectionString("claim");
        try
        {
            await ApiFactory.CreateSchemaAsync(db, ct);
            await using var observer = new NpgsqlConnection(db);
            await observer.OpenAsync(ct);
            var origin = Guid.NewGuid();
            var token = Guid.NewGuid();
            var replacement = Guid.NewGuid();

            async Task<object?> Scalar(string sql, params object[] values)
            {
                await using var command = new NpgsqlCommand(sql, observer);
                foreach (var value in values) command.Parameters.AddWithValue(value);
                return await command.ExecuteScalarAsync(ct);
            }

            Assert.Equal(true, await Scalar("SELECT dispatch.bind($1)", origin));
            Assert.Equal(false, await Scalar("SELECT dispatch.bind($1)", Guid.NewGuid()));
            var id = Assert.IsType<Guid>(await Scalar("SELECT dispatch.enqueue($1,'mail','{}',clock_timestamp(),0)", origin));
            const string reserve = "SELECT body FROM dispatch.reserve($1,'mail',$2,$3,$4)";
            const string finish = "SELECT dispatch.finish($1,$2,NULL,'{}',clock_timestamp(),0)";
            await using (var active = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(db) { Pooling = false }.ConnectionString))
            {
                await active.OpenAsync(ct);
                await using var command = new NpgsqlCommand("SELECT pg_advisory_lock(12345::bigint)", active);
                await command.ExecuteNonQueryAsync(ct);
                Assert.Equal("{}", await Scalar(reserve, origin, id, token, 12345L));
                Assert.Equal(DBNull.Value, await Scalar(reserve, origin, id, replacement, 23456L));
            }

            // El cierre del cliente puede adelantarse a la liberación del lock en PostgreSQL.
            // La transacción implícita termina antes de intentar la nueva reserva.
            await Scalar("SELECT pg_advisory_xact_lock(12345::bigint)");
            Assert.Equal("{}", await Scalar(reserve, origin, id, replacement, 23456L));
            Assert.Equal(false, await Scalar(finish, id, token));
            Assert.Equal(true, await Scalar(finish, id, replacement));
            Assert.Equal(false, await Scalar(finish, id, replacement));
            Assert.Equal(1L, await Scalar("SELECT count(*) FROM dispatch.events WHERE completed_at IS NULL"));
            Assert.Equal(false, await Scalar("SELECT dispatch.release($1)", origin));
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(db);
        }
    }

    [Fact]
    public async Task Switching_transports_requires_drained_work_in_both_directions()
    {
        var ct = TestContext.Current.CancellationToken;
        var db = factory.NewDatabaseConnectionString("cutover");
        try
        {
            await ApiFactory.CreateSchemaAsync(db, ct);
            await using var connection = new NpgsqlConnection(db);
            await connection.OpenAsync(ct);
            await using var legacy = new NpgsqlCommand("""
                CREATE SCHEMA wolverine;
                CREATE TABLE wolverine.wolverine_incoming_envelopes(status text);
                INSERT INTO wolverine.wolverine_incoming_envelopes VALUES ('Scheduled')
                """, connection);
            await legacy.ExecuteNonQueryAsync(ct);
            await using var bind = new NpgsqlCommand("SELECT dispatch.bind($1)", connection);
            var origin = Guid.NewGuid();
            bind.Parameters.AddWithValue(origin);
            Assert.Equal(false, await bind.ExecuteScalarAsync(ct));
            legacy.CommandText = "UPDATE wolverine.wolverine_incoming_envelopes SET status = 'Handled'";
            await legacy.ExecuteNonQueryAsync(ct);
            Assert.Equal(true, await bind.ExecuteScalarAsync(ct));
            legacy.CommandText = "INSERT INTO wolverine.wolverine_incoming_envelopes VALUES ('Incoming')";
            await Assert.ThrowsAsync<PostgresException>(() => legacy.ExecuteNonQueryAsync(ct));
            await using var alarm = new NpgsqlCommand("""
                SELECT dispatch.enqueue($1,'scheduled-jobs-changed','{}',clock_timestamp() + interval '1 year',0,true)
                """, connection);
            alarm.Parameters.AddWithValue(origin);
            var id = Assert.IsType<Guid>(await alarm.ExecuteScalarAsync(ct));
            bind.CommandText = "SELECT dispatch.release($1)";
            Assert.Equal(true, await bind.ExecuteScalarAsync(ct));
            await legacy.ExecuteNonQueryAsync(ct);
            await using var receipt = new NpgsqlCommand("SELECT completed_at IS NOT NULL FROM dispatch.events WHERE id = $1", connection);
            receipt.Parameters.AddWithValue(id);
            Assert.Equal(true, await receipt.ExecuteScalarAsync(ct));
            await using var transaction = await connection.BeginTransactionAsync(ct);
            foreach (var operation in new Infrastructure.Persistence.Migrations.AddDispatchOutbox().DownOperations
                .Cast<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>())
            {
                await using var rollback = new NpgsqlCommand(operation.Sql, connection, transaction);
                await rollback.ExecuteNonQueryAsync(ct);
            }
            await transaction.CommitAsync(ct);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(db);
        }
    }
}
