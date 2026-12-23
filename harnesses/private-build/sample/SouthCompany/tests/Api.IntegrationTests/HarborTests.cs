using System.Net;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Persistence.Seed;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Harbor;

/// <summary>A module that is only a report: the template gives its routes. The module of the other company does not exist here.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class HarborTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task In_its_installation_its_report_is_there_and_nothing_else()
    {
        var database = factory.NewDatabaseConnectionString("harbor");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", database)
            .UseSetting("Installation:Id", "south")
            .UseSetting("Modules:Harbor:Enabled", "true"));
        await host.Services.SeedDatabaseAsync(Ct);
        using var client = host.CreateClient();
        var token = (await client.LoginAsync(factory, ApiFactory.AdminEmail)).AccessToken;

        using var report = await client.GetWithTokenAsync("/api/reports/harbor-docks", token);
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        Assert.Equal("Muelles", (await report.ReadJsonAsync()).GetProperty("title").GetString());
        using var reports = await client.GetWithTokenAsync("/api/reports", token);
        var listed = Assert.Single((await reports.ReadJsonAsync()).EnumerateArray());
        Assert.Equal(("Muelles", JsonValueKind.Null), (listed.GetProperty("title").GetString(), listed.GetProperty("area").ValueKind));
        using var catalog = await client.GetWithTokenAsync("/api/permissions", token);
        var permissions = await catalog.Content.ReadAsStringAsync(Ct);
        Assert.Contains("harbor.read", permissions, StringComparison.Ordinal);
        Assert.DoesNotContain("lighthouse", permissions, StringComparison.OrdinalIgnoreCase);
    }
}
