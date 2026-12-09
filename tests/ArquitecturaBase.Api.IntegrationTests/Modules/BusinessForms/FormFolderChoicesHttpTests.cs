using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;
using P = ArquitecturaBase.Domain.Modules.BusinessForms.BusinessFormsPermissions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

public sealed partial class FormFolderHttpTests
{
    [Fact]
    public async Task The_form_choices_are_private_searchable_and_paged_with_only_active_forms_and_drafts()
    {
        using var anonymous = factory.CreateClient();
        using var designs = await OperatorAsync(P.Read);
        // Manage includes Read. The dialog is also available when only Manage was granted explicitly.
        using var manager = await OperatorAsync(P.Manage);
        var search = Unique("Carpeta consulta");
        var actor = Actor(manager);
        var first = await SeedFormAsync(actor, search + " A borrador", published: false);
        var second = await SeedFormAsync(actor, search + " B publicado");
        await SeedFormAsync(actor, search + " C baja", deactivated: true);
        var deleted = await SeedFormAsync(actor, search + " D eliminado", published: false);
        await factory.ExecuteDbContextAsync(async db =>
        {
            db.Set<BusinessFormDefinition>().Remove(await db.Set<BusinessFormDefinition>().SingleAsync(value => value.Id == deleted, Ct));
            await db.SaveChangesAsync(Ct);
        });
        const string path = "/api/forms/folders/form-choices";
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await designs.GetAsync(path, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await manager.GetAsync(path + "?pageSize=0", Ct)).StatusCode);

        var query = path + $"?pageSize=1&search={Uri.EscapeDataString(search.ToUpperInvariant())}";
        using var firstPage = await manager.GetAsync(query + "&page=1", Ct);
        Assert.Equal(HttpStatusCode.OK, firstPage.StatusCode);
        Assert.True(firstPage.Headers.CacheControl?.NoStore);
        var page = await firstPage.ReadJsonAsync();
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.True(page.GetProperty("hasNext").GetBoolean());
        var option = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(first, option.GetProperty("id").GetGuid());
        Assert.Equal(search + " A borrador", option.GetProperty("name").GetString());
        Assert.True(option.GetProperty("isDraft").GetBoolean());
        Assert.Equal(3, option.EnumerateObject().Count());

        using var nextPage = await manager.GetAsync(query + "&page=2", Ct);
        Assert.Equal(HttpStatusCode.OK, nextPage.StatusCode);
        page = await nextPage.ReadJsonAsync();
        Assert.False(page.GetProperty("hasNext").GetBoolean());
        option = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(second, option.GetProperty("id").GetGuid());
        Assert.False(option.GetProperty("isDraft").GetBoolean());
    }

    [Fact]
    public async Task The_membership_can_include_the_names_of_its_selectable_forms()
    {
        using var designs = await OperatorAsync(P.Read);
        using var manager = await OperatorAsync(P.Manage);
        var actor = Actor(manager);
        var folder = await CreateAsync(manager, null, Unique("Compras"));
        var draftName = Unique("Borrador");
        var publishedName = Unique("Orden de compra");
        var draft = await SeedFormAsync(actor, draftName, published: false);
        var published = await SeedFormAsync(actor, publishedName);
        var deactivated = await SeedFormAsync(actor, Unique("Dada de baja"), deactivated: true);
        foreach (var form in new[] { draft, published, deactivated })
            await FileAsync(manager, "definitions", form, folder.Id);

        var path = $"/api/forms/folders/{folder.Id}/forms";
        using var defaultRead = await manager.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, defaultRead.StatusCode);
        var membership = await defaultRead.ReadJsonAsync();
        var formIds = FormIds(membership);
        Assert.Equal(new[] { draft, published, deactivated }.Order(), formIds.Order());
        Assert.False(membership.TryGetProperty("choices", out _));
        Assert.Equal(HttpStatusCode.Forbidden, (await designs.GetAsync(path + "?includeChoices=true", Ct)).StatusCode);

        using var selected = await manager.GetAsync(path + "?includeChoices=true", Ct);
        Assert.Equal(HttpStatusCode.OK, selected.StatusCode);
        membership = await selected.ReadJsonAsync();
        Assert.Equal(formIds, FormIds(membership));
        Assert.Equal(new[] { (draft, draftName, true), (published, publishedName, false) },
            membership.GetProperty("choices").EnumerateArray().Select(choice =>
                (choice.GetProperty("id").GetGuid(), choice.GetProperty("name").GetString()!, choice.GetProperty("isDraft").GetBoolean())));
    }
}
