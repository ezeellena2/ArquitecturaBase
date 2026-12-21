using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

/// <summary>
/// El PostgreSQL de las pruebas se parece al de Azure, que corre sin JIT. Con el JIT prendido, una consulta grande tardaba
/// segundos sólo en compilarse y cortaba por timeout pruebas que en Azure tardan milisegundos.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ApiFactoryPostgresTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_postgres_of_the_tests_runs_with_jit_off_like_azure()
    {
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("SHOW jit", connection);

        Assert.Equal("off", (string?)await command.ExecuteScalarAsync(Ct));
    }
}
