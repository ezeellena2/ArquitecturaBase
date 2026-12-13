using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

public sealed partial class FormCatalogEndpointsTests
{
    // EC-7: a save that keeps its fields loads only the options it changes and the source options they name, and answers the same
    // detail GET reads after the commit. Before, every save loaded the 300 options and the 300 of the source.
    [Fact]
    public async Task Saving_an_option_with_the_same_fields_loads_neither_the_catalog_nor_its_source()
    {
        using var client = await OperatorAsync(BusinessFormsPermissions.CatalogsRead, BusinessFormsPermissions.CatalogsManage);
        var suffix = Guid.NewGuid().ToString("N");
        var zones = Enumerable.Range(1, 300).Select(index => Item($"z{index}", null, $"Z{index}", $"Zona {index}", null, true)).ToArray();
        using var createdSource = await client.PostAsJsonAsync("/api/forms/catalogs", new
        {
            name = new { es = "Zonas " + suffix, en = "Zones" }, description = new { es = "", en = "" }, items = zones,
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, createdSource.StatusCode);
        var source = await createdSource.ReadJsonAsync();
        var sourceId = source.GetProperty("catalog").GetProperty("id").GetGuid();
        Guid Zone(int index) => source.GetProperty("itemIdentityMap").GetProperty($"z{index}").GetGuid();

        var fields = new[] { FieldPayload(null, "catalog", sourceId, key: "zone"), FieldPayload(null, "text", unique: true, key: "tax") };
        using var createdCatalog = await client.PostAsJsonAsync("/api/forms/catalogs", new
        {
            name = new { es = "Clientes " + suffix, en = "Customers" }, description = new { es = "", en = "" }, fields,
            items = Array.Empty<object>(),
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, createdCatalog.StatusCode);
        var catalog = await createdCatalog.ReadJsonAsync();
        var catalogId = catalog.GetProperty("catalog").GetProperty("id").GetGuid();
        var zoneId = catalog.GetProperty("fieldIdentityMap").GetProperty("zone").GetGuid();
        var taxId = catalog.GetProperty("fieldIdentityMap").GetProperty("tax").GetGuid();
        var savedFields = new[] { FieldPayload(zoneId, "catalog", sourceId, key: "zone"), FieldPayload(taxId, "text", unique: true, key: "tax") };
        var path = $"/api/forms/catalogs/{catalogId}";
        using var filled = await client.PutAsJsonAsync(path, new
        {
            expectedRevision = 1, name = new { es = "Clientes " + suffix, en = "Customers" }, description = new { es = "", en = "" }, fields = savedFields,
            items = Enumerable.Range(1, 300).Select(index => new
            {
                localId = $"o{index}", itemId = (Guid?)null, code = $"O{index}", text = new { es = $"Opción {index}", en = (string?)null }, isActive = true,
                fields = new Dictionary<string, string?> { [zoneId.ToString("D")] = Zone(index).ToString("D"), [taxId.ToString("D")] = $"T{index}" },
            }).ToArray(),
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, filled.StatusCode);
        var first = (await filled.ReadJsonAsync()).GetProperty("itemIdentityMap").GetProperty("o1").GetGuid();

        using var sql = factory.CaptureSqlCommands();
        using var saved = await client.PutAsJsonAsync(path, new
        {
            expectedRevision = 2, name = new { es = "Clientes " + suffix, en = "Customers" }, description = new { es = "", en = "" }, fields = savedFields,
            items = new[]
            {
                new
                {
                    localId = "o1", itemId = (Guid?)first, code = "O1", text = new { es = "Opción uno", en = (string?)null }, isActive = true,
                    fields = new Dictionary<string, string?> { [zoneId.ToString("D")] = Zone(2).ToString("D"), [taxId.ToString("D")] = "T1-B" },
                },
            },
        }, Ct);

        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var optionLoads = sql.Commands.Where(command => command.CommandText.Contains("FROM \"BusinessFormCatalogItems\" AS b", StringComparison.Ordinal)
            && command.CommandText.Contains("b.\"FieldValuesJson\"", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(optionLoads);
        Assert.All(optionLoads, command => Assert.Contains("= ANY (", command.CommandText, StringComparison.Ordinal));
        var body = (await saved.ReadJsonAsync()).GetProperty("catalog");
        Assert.Equal(300, body.GetProperty("itemsCount").GetInt32());
        Assert.Equal(3, body.GetProperty("revision").GetInt64());
        Assert.Equal([300, 300], body.GetProperty("fields").EnumerateArray().Select(field => field.GetProperty("valuesCount").GetInt32()));
        // The same detail GET reads, by value: jsonb gives the names back with their keys in another order.
        using var detail = await client.GetAsync(path, Ct);
        var read = await detail.ReadJsonAsync();
        Assert.True(JsonElement.DeepEquals(body, read), $"PUT: {body.GetRawText()}{Environment.NewLine}GET: {read.GetRawText()}");

        var values = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormCatalogItem>().Where(item => item.Id == first)
            .Select(item => item.FieldValuesJson).SingleAsync(Ct));
        var stored = JsonDocument.Parse(values).RootElement;
        Assert.Equal(Zone(2).ToString("D"), stored.GetProperty(zoneId.ToString("D")).GetString());
        Assert.Equal("T1-B", stored.GetProperty(taxId.ToString("D")).GetString());
    }
}
