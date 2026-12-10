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

[Collection(ApiTestGroup.Name)]
public sealed class FormEntryCatalogBudgetTests(ApiFactory factory, ITestOutputHelper output)
{
    private const int ItemCount = 5_000;
    private const int RowBudget = 50;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_large_catalog_with_two_sources_keeps_each_entry_read_under_the_row_budget()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        var catalogs = await SeedCatalogsAsync(scenario);
        using var manager = scenario.Client();
        using var person = scenario.Client(actor: scenario.FirstId);
        var draft = scenario.CheckPayload();
        draft.Remove("expectedRevision");
        draft["prefix"] = "EC" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        draft["requestId"] = Guid.NewGuid().ToString("D");
        var question = draft["draft"]!["fields"]![0]!.AsObject();
        question.Remove("fieldId");
        question["source"] = new JsonObject { ["catalog"] = catalogs.CatalogId.ToString("D") };
        using var created = await manager.PostAsJsonAsync("/api/forms/definitions", draft, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        scenario.RememberSaved(await created.ReadJsonAsync());
        var version = await scenario.PublishForPreparationAsync(factory, Ct);
        var baseRoute = $"/api/forms/entries/{scenario.DefinitionId}";
        using var attribute = await manager.PostAsJsonAsync("/api/forms/person-attributes",
            new { key = "sized_catalog", name = new { es = "Opción de prueba" }, type = "Catalog", sourceCatalogId = catalogs.CatalogId }, Ct);
        Assert.Equal(HttpStatusCode.OK, attribute.StatusCode);
        var attributeId = (await attribute.ReadJsonAsync()).GetProperty("id").GetGuid();

        var detail = await MeasureAsync(scenario, "GET catalog", () => manager.GetAsync($"/api/forms/catalogs/{catalogs.CatalogId}", Ct),
            body => Assert.Equal(ItemCount, body.GetProperty("itemsCount").GetInt32()));
        var entry = await MeasureAsync(scenario, "GET entry", () => person.GetAsync(baseRoute, Ct),
            body => Assert.Equal(scenario.QuestionId, Assert.Single(body.GetProperty("questions").EnumerateArray()).GetProperty("fieldId").GetGuid()));
        var page = await MeasureAsync(scenario, "GET options", () => person.GetAsync(
            $"{baseRoute}/versions/{version}/questions/{scenario.QuestionId}/options?page=1&pageSize=20", Ct), body =>
        {
            Assert.Equal(ItemCount, body.GetProperty("totalCount").GetInt32());
            var items = body.GetProperty("items");
            Assert.Equal(20, items.GetArrayLength());
            Assert.Equal("A0001 · B0001", items[0].GetProperty("title").GetString());
            Assert.Equal("A0020 · B0020", items[19].GetProperty("title").GetString());
        });
        var personData = await MeasureAsync(scenario, "PUT person data",
            () => manager.PutAsJsonAsync($"/api/forms/person-data/{scenario.FirstId}", new
            {
                expectedRevision = 1,
                values = new Dictionary<string, string> { [attributeId.ToString("D")] = catalogs.FirstItemId.ToString("D") },
            }, Ct), body => Assert.Equal(catalogs.FirstItemId,
                body.GetProperty("values").GetProperty(attributeId.ToString("D")).GetProperty("value").GetGuid()));

        var measurements = new[] { detail, entry, page, personData };
        Assert.All(measurements, measurement =>
            Assert.True(measurement.Rows <= RowBudget,
                $"{measurement.Route}: {measurement.Rows} rows from catalog queries, budget {RowBudget}."));
    }

    private async Task<(string Route, long Rows)> MeasureAsync(FormRecipientScenario scenario, string route,
        Func<Task<HttpResponseMessage>> call, Action<JsonElement> assert)
    {
        CapturedSqlCommand[] queries;
        using (var capture = factory.CaptureSqlCommands())
        {
            using var response = await call();
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            assert(await response.ReadJsonAsync());
            queries = capture.Commands.Where(command => command.CommandText.Contains("\"BusinessFormCatalogItems\"", StringComparison.Ordinal)).ToArray();
        }

        Assert.NotEmpty(queries);
        var rows = await scenario.ScopeAsync(async services =>
        {
            var database = services.GetRequiredService<ApplicationDbContext>().Database;
            await database.OpenConnectionAsync(Ct);
            try
            {
                var connection = (NpgsqlConnection)database.GetDbConnection();
                var result = new List<long>();
                foreach (var query in queries)
                {
                    Assert.Matches(@"^\s*(SELECT|WITH)\b", query.CommandText);
                    await using var explain = connection.CreateCommand();
                    explain.CommandText = "EXPLAIN (ANALYZE, FORMAT JSON, TIMING OFF) " + query.CommandText;
                    foreach (var parameter in query.Parameters)
                    {
                        var bound = new NpgsqlParameter(parameter.ParameterName, parameter.Value ?? DBNull.Value) { DbType = parameter.DbType };
                        explain.Parameters.Add(bound);
                    }
                    using var plan = JsonDocument.Parse((string)(await explain.ExecuteScalarAsync(Ct))!);
                    var root = plan.RootElement[0].GetProperty("Plan");
                    Assert.Equal(1m, root.GetProperty("Actual Loops").GetDecimal());
                    result.Add((long)root.GetProperty("Actual Rows").GetDecimal());
                }
                return result;
            }
            finally { await database.CloseConnectionAsync(); }
        });
        output.WriteLine($"{route}: {rows.Sum()} rows returned by {rows.Count} catalog queries ({string.Join(", ", rows)}).");
        return (route, rows.Sum());
    }

    private static Task<(Guid CatalogId, Guid FirstItemId)> SeedCatalogsAsync(FormRecipientScenario scenario) => scenario.ScopeAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var names = new Dictionary<string, string> { ["es"] = "Opciones de prueba", ["en"] = "Sample options" };
        var main = BusinessFormCatalog.CreateManual("es", names, names);
        var first = BusinessFormCatalog.CreateManual("es", names, names);
        var second = BusinessFormCatalog.CreateManual("es", names, names);
        var a = new BusinessFormCatalogField(Guid.CreateVersion7(), "source_a", names, "catalog", first.Id, false, false,
            null, null, null, "data", 0, true);
        var b = a with { Id = Guid.CreateVersion7(), Key = "source_b", SourceCatalogId = second.Id, Position = 1 };
        var presentation = JsonSerializer.Serialize(new FormCatalogPresentation([a.Id.ToString("D"), b.Id.ToString("D")], []), JsonSerializerOptions.Web);
        Assert.True(main.SetFields([a, b], presentation).IsSuccess);
        db.AddRange(main, first, second);
        await db.SaveChangesAsync(Ct);
        Guid firstItemId = default;
        for (var position = 1; position <= ItemCount; position++)
        {
            var number = position.ToString("0000", CultureInfo.InvariantCulture);
            var originA = first.AddManualItem("A" + number, "A" + number, "A-en-" + number, null, null, position).Value;
            var originB = second.AddManualItem("B" + number, "B" + number, "B-en-" + number, null, null, position).Value;
            var item = main.AddManualItem("C" + number, "C" + number, "C-en-" + number, null, null, position).Value;
            var values = JsonSerializer.Serialize(new Dictionary<Guid, Guid> { [a.Id] = originA.Id, [b.Id] = originB.Id });
            Assert.True(main.SetManualItemFields(item, values).IsSuccess);
            db.AddRange(originA, originB, item);
            if (position == 1) firstItemId = item.Id;
        }
        await db.SaveChangesAsync(Ct);
        return (main.Id, firstItemId);
    });
}
