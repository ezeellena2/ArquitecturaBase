using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using P = ArquitecturaBase.Domain.Modules.BusinessForms.BusinessFormsPermissions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

// IW1-B with PostgreSQL: the emoji of a form and of a catalog is saved on its own, applies at once in every listing and does not touch
// the revision.
public sealed partial class FormFolderHttpTests
{
    [Fact]
    public async Task The_emoji_of_a_form_is_saved_without_publishing_and_reaches_its_listings_and_the_menu()
    {
        using var manager = await OperatorAsync(P.Read, P.Manage, P.RecordsRead, P.RecordsCreate);
        var name = Unique("Lluvia");
        var form = await SeedFormAsync(Actor(manager), name);
        var folder = await CreateAsync(manager, null, Unique("Campo"), "🌾");
        await FileAsync(manager, "definitions", form, folder.Id);
        var route = $"/api/forms/definitions/{form}/icon";
        var revision = (await (await manager.GetAsync($"/api/forms/definitions/{form}", Ct)).ReadJsonAsync()).GetProperty("definition").GetProperty("revision").GetInt64();

        using var saved = await manager.PutAsJsonAsync(route, new { expectedIcon = (string?)null, icon = "🌧️" }, Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal("🌧️", (await saved.ReadJsonAsync()).GetProperty("icon").GetString());

        var detail = await (await manager.GetAsync($"/api/forms/definitions/{form}", Ct)).ReadJsonAsync();
        Assert.Equal(("🌧️", revision), (detail.GetProperty("icon").GetString(), detail.GetProperty("definition").GetProperty("revision").GetInt64()));
        var query = $"?search={Uri.EscapeDataString(name)}";
        var designs = await (await manager.GetAsync("/api/forms/definitions" + query, Ct)).ReadJsonAsync();
        var overview = (await (await manager.GetAsync("/api/forms/overview" + query, Ct)).ReadJsonAsync()).GetProperty("forms");
        foreach (var page in new[] { designs, overview })
            Assert.Equal("🌧️", Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("icon").GetString());
        var menu = Menu(await (await manager.GetAsync("/api/forms/menu", Ct)).ReadJsonAsync(), folder.Id);
        Assert.Equal(("🌾", "🌧️"), (menu.GetProperty("icon").GetString(), menu.GetProperty("forms")[0].GetProperty("icon").GetString()));

        using var stale = await manager.PutAsJsonAsync(route, new { expectedIcon = (string?)null, icon = "🚜" }, Ct);
        Assert.Equal((HttpStatusCode.Conflict, "Forms.Icon.Changed"), (stale.StatusCode, (await stale.ReadJsonAsync()).GetProperty("code").GetString()));
        using var invalid = await manager.PutAsJsonAsync(route, new { expectedIcon = "🌧️", icon = "tractor" }, Ct);
        var error = await invalid.ReadJsonAsync();
        Assert.Equal((HttpStatusCode.BadRequest, "Forms.Icon.Invalid"), (invalid.StatusCode, error.GetProperty("code").GetString()));
        Assert.True(error.GetProperty("errors").TryGetProperty("icon", out _));

        using var removed = await manager.PutAsJsonAsync(route, new { expectedIcon = "🌧️", icon = (string?)null }, Ct);
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.False((await (await manager.GetAsync($"/api/forms/definitions/{form}", Ct)).ReadJsonAsync()).TryGetProperty("icon", out _));
        using var missing = await manager.PutAsJsonAsync($"/api/forms/definitions/{Guid.NewGuid()}/icon", new { icon = "🚜" }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task The_emoji_of_a_catalog_asks_for_its_own_permissions_and_reaches_its_list_and_detail()
    {
        using var manager = await OperatorAsync(P.CatalogsRead, P.CatalogsManage);
        using var reader = await OperatorAsync(P.CatalogsRead, P.Read, P.Manage);
        var name = Unique("Lotes");
        var catalog = await SeedCatalogAsync(name);
        var route = $"/api/forms/catalogs/{catalog}/icon";

        using var forbidden = await reader.PutAsJsonAsync(route, new { icon = "🌾" }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        using var formForbidden = await manager.PutAsJsonAsync($"/api/forms/definitions/{Guid.NewGuid()}/icon", new { icon = "🌾" }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, formForbidden.StatusCode);
        using var saved = await manager.PutAsJsonAsync(route, new { icon = "🌾" }, Ct);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);

        var detail = await (await manager.GetAsync($"/api/forms/catalogs/{catalog}", Ct)).ReadJsonAsync();
        Assert.Equal("🌾", detail.GetProperty("icon").GetString());
        var item = Assert.Single((await (await manager.GetAsync($"/api/forms/catalogs?search={Uri.EscapeDataString(name)}", Ct)).ReadJsonAsync())
            .GetProperty("items").EnumerateArray());
        Assert.Equal("🌾", item.GetProperty("icon").GetString());
    }

    // The previous version drew a menu with one of its 204 names: each has its emoji in AddFormIcons.
    [Fact]
    public void The_migration_gives_every_drawing_a_valid_emoji()
    {
        using var scope = factory.Services.CreateScope();
        using var db = new ApplicationDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>());
        var migrations = db.Database.GetMigrations().ToList();
        var last = migrations.Single(migration => migration.EndsWith("_AddFormIcons", StringComparison.Ordinal));

        var script = db.GetService<IMigrator>().GenerateScript(migrations[migrations.IndexOf(last) - 1], last);
        var pairs = DrawingPair().Matches(script).Select(match => (Name: match.Groups[1].Value, Icon: match.Groups[2].Value)).ToArray();

        Assert.Equal(203, pairs.Length);
        Assert.Equal(203, pairs.Select(pair => pair.Name).Distinct().Count());
        Assert.All(pairs, pair => Assert.True(FormIcon.IsValid(pair.Icon), pair.Name));
    }

    [GeneratedRegex(@"\('([a-z0-9-]+)', '([^']+)'\)")]
    private static partial Regex DrawingPair();
}
