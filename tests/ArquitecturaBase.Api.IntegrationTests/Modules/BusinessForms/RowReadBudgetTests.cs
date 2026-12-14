using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

/// <summary>
/// R3, sin JSON ni tablas enteras al leer (paso 16 de la revisión integral del 12/12): lo que una pantalla de catálogos lee no
/// crece con lo que no muestra. El catálogo que se abre conserva sus 25 opciones mientras su fuente pasa de 25 a 2.500 y sus
/// respuestas de 2 a 600; leer la lista, el detalle o una página, renombrarlo o borrar una opción sin uso no entrega más filas a
/// .NET ni recorre más de ninguna tabla (<see cref="RowReadBudget"/>). Así se veían el PUT que cargaba el catálogo entero con sus fuentes (EC-7), los usos de
/// una opción que recorrían el JSON de toda la base y los usos que leían el historial de respuestas (A5).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class RowReadBudgetTests(ApiFactory factory, ITestOutputHelper output)
{
    private const int Options = 25;
    private const int GrownSource = 2_500;
    private const int FewResponses = 2;
    private const int ManyResponses = 600;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // Lo que hoy recorre más filas de una tabla cuando crece lo que la pantalla no muestra, «ruta → tabla», con su ticket: sale
    // de la lista cuando se arregla. Lo que se entrega a .NET no tiene excepciones.
    private static readonly Dictionary<string, string> KnownGrowth = new(StringComparer.Ordinal)
    {
        // Guardar valida la fuente de cada campo con su fila entera, que cuenta todas sus opciones.
        ["PUT /api/forms/catalogs/{id} (nombre) → BusinessFormCatalogItems"] = "AB-358",
        ["PUT /api/forms/catalogs/{id} (borrar una opción) → BusinessFormCatalogItems"] = "AB-358",
    };

    [Fact]
    public async Task A_page_by_its_index_reads_the_same_rows_at_both_volumes_and_a_whole_source_read_grows()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        var seeded = await SeedAsync(scenario);
        var page = Read("""
            SELECT "Id" FROM "BusinessFormCatalogItems" WHERE "CatalogId" = @catalog AND "IsActive" ORDER BY "Position", "Id" LIMIT 20
            """, seeded.SourceId);
        var whole = Read("""SELECT "Id" FROM "BusinessFormCatalogItems" WHERE "CatalogId" = @catalog""", seeded.SourceId);
        var smallPage = await MeasureAsync(scenario, [page]);
        var smallWhole = await MeasureAsync(scenario, [whole]);

        await GrowAsync(scenario, seeded);
        var largePage = await MeasureAsync(scenario, [page]);
        var largeWhole = await MeasureAsync(scenario, [whole]);

        // Lo que se entrega es exacto; lo que se recorre depende del plan, que con la tabla chica puede ser leerla entera.
        Assert.Equal((20, 20), (smallPage.Returned, largePage.Returned));
        Assert.True(largePage.Read <= smallPage.Read, $"{smallPage} → {largePage}");
        Assert.Equal((Options, GrownSource), (smallWhole.Returned, largeWhole.Returned));
        Assert.True(largeWhole.Read >= smallWhole.Read + GrownSource - Options, $"{smallWhole} → {largeWhole}");
    }

    [Fact]
    public async Task Catalog_screens_read_the_same_rows_while_their_source_and_responses_grow()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        var seeded = await SeedAsync(scenario);
        using var client = scenario.Client();

        var small = await MeasureScreensAsync(scenario, client, seeded, seeded.UnusedItemIds[0], "Antes");
        await GrowAsync(scenario, seeded);
        var large = await MeasureScreensAsync(scenario, client, seeded, seeded.UnusedItemIds[1], "Después");

        var returned = small.Keys.Where(route => large[route].Total.Returned > small[route].Total.Returned)
            .Select(route => $"{route}: {small[route].Total.Returned} → {large[route].Total.Returned}").ToArray();
        Assert.True(returned.Length == 0,
            $"Reads that hand .NET more rows while what the screen does not show grows:{Environment.NewLine}{string.Join(Environment.NewLine, returned)}");
        // Una tabla crece si se recorren más filas que las del catálogo que se muestra: lo que crece con la fuente o con las
        // respuestas suma cientos, y un plan con otro índice cambia unas pocas.
        var grown = small.Keys.SelectMany(route => large[route].ByTable
                .Where(table => table.Value > small[route].ByTable.GetValueOrDefault(table.Key) + Options)
                .Select(table => (Key: $"{route} → {table.Key}", Value: $"{small[route].ByTable.GetValueOrDefault(table.Key)} → {table.Value}")))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var unexpected = grown.Where(pair => !KnownGrowth.ContainsKey(pair.Key)).Select(pair => $"{pair.Key}: {pair.Value}").ToArray();
        var fixedGrowth = KnownGrowth.Keys.Where(route => !grown.ContainsKey(route)).ToArray();
        Assert.True(unexpected.Length == 0,
            $"Reads that grow with what the screen does not show:{Environment.NewLine}{string.Join(Environment.NewLine, unexpected)}");
        Assert.True(fixedGrowth.Length == 0,
            $"They no longer grow; take them out of KnownGrowth:{Environment.NewLine}{string.Join(Environment.NewLine, fixedGrowth)}");
    }

    private sealed record RouteRows(RowsRead Total, IReadOnlyDictionary<string, long> ByTable);

    private async Task<Dictionary<string, RouteRows>> MeasureScreensAsync(FormRecipientScenario scenario, HttpClient client, Seeded seeded,
        Guid unusedItemId, string label)
    {
        var catalog = $"/api/forms/catalogs/{seeded.CatalogId}";
        var screens = new Dictionary<string, RouteRows>(StringComparer.Ordinal)
        {
            ["GET /api/forms/catalogs"] = await MeasureRouteAsync(scenario,
                () => client.GetAsync($"/api/forms/catalogs?search={seeded.Token}&page=1&pageSize=20", Ct)),
            ["GET /api/forms/catalogs/{id}"] = await MeasureRouteAsync(scenario, () => client.GetAsync(catalog, Ct)),
            ["GET /api/forms/catalogs/{id}/items"] = await MeasureRouteAsync(scenario,
                () => client.GetAsync($"{catalog}/items?page=1&pageSize=20", Ct)),
        };
        var renaming = Edit(await RevisionAsync(client, catalog), $"{label} {seeded.Token}");
        screens["PUT /api/forms/catalogs/{id} (nombre)"] = await MeasureRouteAsync(scenario,
            () => client.PutAsJsonAsync(catalog, renaming, Ct));
        var deleting = Edit(await RevisionAsync(client, catalog), $"{label} {seeded.Token}");
        deleting["deleteItemIds"] = new JsonArray(unusedItemId.ToString("D"));
        screens["PUT /api/forms/catalogs/{id} (borrar una opción)"] = await MeasureRouteAsync(scenario,
            () => client.PutAsJsonAsync(catalog, deleting, Ct));
        return screens;
    }

    private async Task<RouteRows> MeasureRouteAsync(FormRecipientScenario scenario, Func<Task<HttpResponseMessage>> call)
    {
        IReadOnlyList<CapturedSqlCommand> commands;
        using (var capture = factory.CaptureSqlCommands())
        {
            using var response = await call();
            Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            commands = capture.Commands;
        }

        var statements = await scenario.ScopeAsync(async services =>
        {
            var database = services.GetRequiredService<ApplicationDbContext>().Database;
            await database.OpenConnectionAsync(Ct);
            try
            {
                return await RowReadBudget.MeasureStatementsAsync(database.GetDbConnection(), commands, Ct);
            }
            finally
            {
                await database.CloseConnectionAsync();
            }
        });
        output.WriteLine(string.Join(Environment.NewLine, statements.OrderByDescending(statement => statement.Rows.Read).Take(3)
            .Select(statement => $"{statement.Rows} [{string.Join(", ", statement.Tables.Select(table => $"{table.Key}={table.Value}"))}]: {Shorten(statement.Sql)}")));
        return new(new(statements.Sum(statement => statement.Rows.Returned), statements.Sum(statement => statement.Rows.Read)),
            statements.SelectMany(statement => statement.Tables).GroupBy(table => table.Key, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.Sum(table => table.Value), StringComparer.Ordinal));
    }

    private static Task<RowsRead> MeasureAsync(FormRecipientScenario scenario, IReadOnlyList<CapturedSqlCommand> commands) =>
        scenario.ScopeAsync(async services =>
        {
            var database = services.GetRequiredService<ApplicationDbContext>().Database;
            await database.OpenConnectionAsync(Ct);
            try
            {
                return await RowReadBudget.MeasureAsync(database.GetDbConnection(), commands, Ct);
            }
            finally
            {
                await database.CloseConnectionAsync();
            }
        });

    private static CapturedSqlCommand Read(string sql, Guid catalogId)
    {
        var parameter = new NpgsqlParameter("catalog", catalogId);
        return new(sql, [new CapturedSqlParameter("catalog", catalogId, parameter.DbType, parameter)], TimeSpan.Zero);
    }

    private static async Task<long> RevisionAsync(HttpClient client, string catalog)
    {
        using var detail = await client.GetAsync(catalog, Ct);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        return (await detail.ReadJsonAsync()).GetProperty("revision").GetInt64();
    }

    private static JsonObject Edit(long revision, string name) => new()
    {
        ["expectedRevision"] = revision,
        ["name"] = new JsonObject { ["es"] = name, ["en"] = name },
        ["description"] = new JsonObject { ["es"] = name, ["en"] = name },
        ["items"] = new JsonArray(),
    };

    private sealed record Seeded(string Token, Guid AuthorId, Guid SourceId, Guid CatalogId, Guid DefinitionId, Guid VersionId,
        Guid QuestionId, Guid UsedItemId, Guid[] UnusedItemIds);

    // Una fuente con 25 opciones, el catálogo que se abre con 25 opciones que nombran cada una a una de la fuente por un campo, y un
    // formulario publicado con dos respuestas que eligen la primera opción del catálogo.
    private static Task<Seeded> SeedAsync(FormRecipientScenario scenario) => scenario.ScopeAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var token = "presupuesto" + Guid.NewGuid().ToString("N")[..10];
        // La fuente no sale en la búsqueda de la lista: lo que muestra la lista no crece.
        var source = BusinessFormCatalog.CreateManual("es", Names("Origen " + Guid.NewGuid().ToString("N")[..10]), Names("Origen"));
        var catalog = BusinessFormCatalog.CreateManual("es", Names("Catálogo " + token), Names("Catálogo " + token));
        var field = new BusinessFormCatalogField(Guid.CreateVersion7(), "origen", Names("Origen"), "catalog", source.Id, false, false,
            null, null, null, "data", 0, true);
        var presentation = JsonSerializer.Serialize(new FormCatalogPresentation([field.Id.ToString("D")], []), JsonSerializerOptions.Web);
        Assert.True(catalog.SetFields([field], presentation).IsSuccess);
        db.AddRange(source, catalog);
        var items = new List<BusinessFormCatalogItem>();
        for (var position = 1; position <= Options; position++)
        {
            var number = position.ToString("0000", CultureInfo.InvariantCulture);
            var origin = source.AddManualItem("F" + number, "Fuente " + number, "Source " + number, null, null, position).Value;
            var item = catalog.AddManualItem("C" + number, "Opción " + number, "Option " + number, null, null, position).Value;
            Assert.True(catalog.SetManualItemFields(item, JsonSerializer.Serialize(new Dictionary<Guid, Guid> { [field.Id] = origin.Id })).IsSuccess);
            db.AddRange(origin, item);
            items.Add(item);
        }

        var definition = BusinessFormDefinition.Create();
        var questionId = Guid.CreateVersion7();
        const string names = """{"es":"Formulario del presupuesto","en":"Budget form"}""";
        const string submit = """{"es":"Enviar","en":"Submit"}""";
        var questions = $$$"""
            [{"fieldId":"{{{questionId:D}}}","type":"choice","label":{"es":"Opción"},"source":{"catalog":"{{{catalog.Id:D}}}"}}]
            """;
        Assert.True(definition.SetDraft(1, "Formulario del presupuesto", names, "P" + token[^8..].ToUpperInvariant(), "es", submit,
            $$"""{"format":1,"fields":{{questions}}}""", 1, creating: true).IsSuccess);
        var version = BusinessFormVersion.Create(definition.Id, 1, new string('0', 64));
        version.SealSchema($$"""{"format":1,"questions":{{questions}}}""");
        version.SealPresentation(names, submit, "es", 1);
        version.SealPublishedCultures(["es"]);
        db.AddRange(definition, version);
        await db.SaveChangesAsync(Ct);

        var seeded = new Seeded(token, scenario.FirstId, source.Id, catalog.Id, definition.Id, version.Id, questionId, items[0].Id,
            [items[^1].Id, items[^2].Id]);
        await AddResponsesAsync(db, services, seeded, FewResponses);
        return seeded;
    });

    // La fuente llega a 2.500 opciones y el formulario, a 60 respuestas; el catálogo que se abre sigue igual.
    private static Task<bool> GrowAsync(FormRecipientScenario scenario, Seeded seeded) => scenario.ScopeAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var source = await db.Set<BusinessFormCatalog>().SingleAsync(value => value.Id == seeded.SourceId, Ct);
        for (var position = Options + 1; position <= GrownSource; position++)
        {
            var number = position.ToString("0000", CultureInfo.InvariantCulture);
            db.Add(source.AddManualItem("F" + number, "Fuente " + number, "Source " + number, null, null, position).Value);
        }

        await db.SaveChangesAsync(Ct);
        await AddResponsesAsync(db, services, seeded, ManyResponses - FewResponses);
        return true;
    });

    private static async Task AddResponsesAsync(ApplicationDbContext db, IServiceProvider services, Seeded seeded, int responses)
    {
        var now = services.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        var definition = await db.Set<BusinessFormDefinition>().SingleAsync(value => value.Id == seeded.DefinitionId, Ct);
        for (var response = 0; response < responses; response++)
        {
            db.Add(BusinessFormRecord.Create(definition.Id, seeded.VersionId, definition.AllocateRecordNumber(), seeded.AuthorId,
                Guid.CreateVersion7(), now, $$"""[{"fieldId":"{{seeded.QuestionId:D}}","value":"{{seeded.UsedItemId:D}}"}]"""));
        }

        await db.SaveChangesAsync(Ct);
        await db.Database.ExecuteSqlRawAsync("""ANALYZE "BusinessFormCatalogItems", "BusinessFormRecords", "BusinessFormCatalogReferences" """, Ct);
    }

    private static string Shorten(string sql)
    {
        var line = sql.ReplaceLineEndings(" ");
        return line.Length <= 400 ? line : line[..400];
    }

    private static Dictionary<string, string> Names(string text) => new() { ["es"] = text, ["en"] = text };
}
