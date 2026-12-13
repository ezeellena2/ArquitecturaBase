using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Persistence;

/// <summary>
/// R1, índices para lo que crece (paso 16 de la revisión integral del 12/12): cada lectura de las rutas GET de la Api
/// puede entrar por un índice. Con <c>enable_seqscan</c> apagado PostgreSQL sólo recorre una tabla entera si ningún
/// índice le sirve, así que alcanza con el arranque, sin sembrar volumen (<see cref="QueryPlanAssert"/>).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class QueryIndexPlanTests(ApiFactory factory)
{
    // Se leen enteras a propósito: la fila de ajustes, los roles y la configuración que cada módulo declara.
    private static readonly HashSet<string> WholeTables =
        new(["SystemSettings", "AspNetRoles", .. ApiTestModules.All.SelectMany(module => module.WholeTables)], StringComparer.Ordinal);

    // Lo que hoy recorre una tabla que crece, con su ticket en el módulo dueño: sale de la lista cuando se arregla.
    private static readonly HashSet<string> KnownGaps =
        new(ApiTestModules.All.SelectMany(module => module.KnownUnindexedReads), StringComparer.Ordinal);

    // El stream de avisos no termina.
    private static readonly HashSet<string> SkippedRoutes = new(StringComparer.Ordinal) { "/api/live-notices" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_lookup_that_an_index_serves_has_no_unindexed_scan()
    {
        var scans = await ExplainAsync("""SELECT "Id" FROM "AspNetUsers" WHERE "NormalizedEmail" = @email""",
            new NpgsqlParameter("email", "NOBODY@EXAMPLE.TEST"));

        Assert.Empty(scans);
    }

    [Fact]
    public async Task A_lookup_by_a_column_without_an_index_names_its_table()
    {
        var scans = await ExplainAsync("""SELECT "Id" FROM "AspNetUsers" WHERE "AccessFailedCount" = @count""",
            new NpgsqlParameter("count", 3));

        Assert.Equal("AspNetUsers", Assert.Single(scans).Table);
    }

    [Fact]
    public async Task Every_read_of_the_get_routes_without_parameters_can_use_an_index()
    {
        var routes = factory.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods
                .Contains("GET", StringComparer.OrdinalIgnoreCase) == true)
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText?.Trim('/'))
            .Where(path => path.StartsWith("/api/", StringComparison.Ordinal) && !path.Contains('{', StringComparison.Ordinal)
                && !SkippedRoutes.Contains(path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(routes);

        // Una base propia, recién sembrada: lo que lee cada ruta no depende de lo que dejaron otras pruebas.
        var database = factory.NewDatabaseConnectionString("query_index_plan");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
        try
        {
            await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", database));
            await host.Services.SeedDatabaseAsync(Ct);
            using var client = host.CreateClient();
            var admin = await AdminUsersApi.SignInAsync(factory, client);
            await using var scope = host.Services.CreateAsyncScope();
            var connection = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.GetDbConnection();
            await connection.OpenAsync(Ct);

            foreach (var route in routes)
            {
                IReadOnlyList<CapturedSqlCommand> commands;
                using (var sql = factory.CaptureSqlCommands())
                {
                    using var response = await admin.SendAsync(HttpMethod.Get, route);
                    commands = sql.Commands;
                }

                foreach (var command in commands.Where(QueryPlanAssert.IsPlannableRead))
                {
                    foreach (var scan in await QueryPlanAssert.FindUnindexedScansAsync(connection, command, WholeTables, Ct))
                    {
                        found.TryAdd($"{route} → {scan.Table}", scan.Filter ?? "(sin filtro)");
                    }
                }
            }
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }

        var unexpected = found.Where(gap => !KnownGaps.Contains(gap.Key)).Select(gap => $"{gap.Key}: {gap.Value}").ToArray();
        var fixedGaps = KnownGaps.Where(gap => !found.ContainsKey(gap)).Order(StringComparer.Ordinal).ToArray();
        Assert.True(unexpected.Length == 0,
            $"Lecturas sin índice:{Environment.NewLine}{string.Join(Environment.NewLine, unexpected)}");
        Assert.True(fixedGaps.Length == 0,
            $"Ya entran por un índice; sacalas de KnownUnindexedReads de su módulo:{Environment.NewLine}{string.Join(Environment.NewLine, fixedGaps)}");
    }

    private async Task<IReadOnlyList<UnindexedScan>> ExplainAsync(string sql, params NpgsqlParameter[] parameters)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var connection = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.GetDbConnection();
        await connection.OpenAsync(Ct);
        var command = new CapturedSqlCommand(sql,
            [.. parameters.Select(parameter => new CapturedSqlParameter(parameter.ParameterName, parameter.Value, parameter.DbType, parameter))],
            TimeSpan.Zero);

        return await QueryPlanAssert.FindUnindexedScansAsync(connection, command, WholeTables, Ct);
    }
}
