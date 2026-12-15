using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Caching;

/// <summary>
/// R8, Redis acotado (paso 16 de la revisión integral del 12/12): con el caché caliente, ninguna pantalla vuelve a leer de
/// PostgreSQL un ajuste de una sola fila que <c>RedisCache</c> ya tiene (los de Configuración y los de cada módulo, que el módulo
/// nombra en <see cref="IApiTestModule.CachedSingletonTables"/>). Una lectura nueva que se saltee el caché vuelve a consultar la
/// fila en cada pedido y la guarda la ve. La revalidación de la marca (304 sin SQL ni lectura del archivo) la prueba
/// <c>BrandImageEndpointsTests</c>, y que dos hosts llenen una entrada una sola vez (M12), <c>RedisCacheConcurrencyTests</c>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class CachedSingletonAndConditionalGetTests(ApiFactory factory)
{
    // El stream de avisos no termina.
    private static readonly HashSet<string> SkippedRoutes = new(StringComparer.Ordinal) { "/api/live-notices" };

    // Las que leen la fila a propósito, con su motivo.
    private static readonly Dictionary<string, string> DirectReads = new(StringComparer.Ordinal)
    {
        ["/api/settings"] = "El editor de Configuración trae la fila con su revisión para el 409; lo abre sólo quien la administra.",
        ["/api/settings/jobs"] = "El editor de Tareas automáticas trae la fila con su revisión para el 409; lo abre sólo quien la administra.",
    };

    private static readonly string[] SingletonTables =
        ["SystemSettings", .. ApiTestModules.All.SelectMany(module => module.CachedSingletonTables)];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_cold_cache_reads_the_settings_row_once_and_a_warm_screen_reads_no_cached_singleton()
    {
        // Una base propia, recién sembrada: el prefijo del caché sale de la base, así que el caché empieza frío.
        var database = factory.NewDatabaseConnectionString("cached_singletons");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        try
        {
            await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", database));
            await host.Services.SeedDatabaseAsync(Ct);
            using var anonymous = host.CreateClient();

            Assert.Contains("SystemSettings", await SingletonReadsAsync(anonymous, "/api/settings/presentation"));
            Assert.Empty(await SingletonReadsAsync(anonymous, "/api/settings/presentation"));

            using var client = host.CreateClient();
            var admin = await AdminUsersApi.SignInAsync(factory, client);
            var found = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var route in Routes(host.Services))
            {
                using (await admin.SendAsync(HttpMethod.Get, route))
                {
                }

                using var sql = factory.CaptureSqlCommands();
                using (await admin.SendAsync(HttpMethod.Get, route))
                {
                }

                var tables = SingletonsIn(sql.Commands);
                if (tables.Length > 0 && !DirectReads.ContainsKey(route))
                {
                    found[route] = string.Join(", ", tables);
                }
            }

            Assert.True(found.Count == 0, "Screens that read a cached singleton from PostgreSQL with the cache warm:"
                + $"{Environment.NewLine}{string.Join(Environment.NewLine, found.Select(pair => $"{pair.Key}: {pair.Value}"))}");
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }

    private async Task<string[]> SingletonReadsAsync(HttpClient client, string route)
    {
        using var sql = factory.CaptureSqlCommands();
        using var response = await client.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return SingletonsIn(sql.Commands);
    }

    private static string[] SingletonsIn(IEnumerable<CapturedSqlCommand> commands) =>
    [
        .. SingletonTables.Where(table => commands.Any(command =>
            command.CommandText.Contains($"\"{table}\"", StringComparison.Ordinal))),
    ];

    private static string[] Routes(IServiceProvider services) =>
    [
        .. services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods
                .Contains("GET", StringComparer.OrdinalIgnoreCase) == true)
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText?.Trim('/'))
            .Where(path => path.StartsWith("/api/", StringComparison.Ordinal) && !path.Contains('{', StringComparison.Ordinal)
                && !SkippedRoutes.Contains(path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];
}
