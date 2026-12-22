using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Domain.UnitTests.Modules.BusinessForms;

// CP1-A, CP3-A and CM1 to CM6: a folder only orders. Its name is unique per parent without telling case apart, and every
// folder shows its emoji (IW1-B), or the default folder without one.
public sealed class BusinessFormFolderTests
{
    [Fact]
    public void A_folder_keeps_its_trimmed_name_and_compares_it_without_case_or_repeated_spaces()
    {
        var folder = BusinessFormFolder.Create(null, "  Mantenimiento   y obras  ", "🌱").Value;

        Assert.Equal("Mantenimiento   y obras", folder.Name);
        Assert.Equal("MANTENIMIENTO Y OBRAS", folder.NormalizedName);
        Assert.Equal(BusinessFormFolder.NormalizeName("mantenimiento y OBRAS"), folder.NormalizedName);
        Assert.Null(folder.ParentId);
        Assert.Null(folder.SystemKey);
        Assert.Equal("🌱", folder.Icon);
        Assert.Equal(1, folder.Revision);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bad\0name")]
    public void An_empty_or_unstorable_name_is_rejected(string? name) =>
        Assert.Equal(FormFolderErrors.NameInvalid, BusinessFormFolder.Create(null, name, null).Error);

    [Fact]
    public void A_name_longer_than_eighty_characters_is_rejected()
    {
        Assert.True(BusinessFormFolder.Create(null, new string('a', BusinessFormFolder.NameMaxLength), null).IsSuccess);
        Assert.Equal(FormFolderErrors.NameInvalid, BusinessFormFolder.Create(null, new string('a', BusinessFormFolder.NameMaxLength + 1), null).Error);
    }

    [Fact]
    public void A_folder_of_any_level_takes_an_emoji_and_shows_the_default_folder_without_one()
    {
        var parent = Guid.NewGuid();

        Assert.Equal("🚚", BusinessFormFolder.Create(null, "Repartos", "🚚").Value.ShownIcon);
        Assert.Equal("🌾", BusinessFormFolder.Create(parent, "Cosecha", "🌾").Value.ShownIcon);
        Assert.Equal(((string?)null, FormIcon.Folder), (BusinessFormFolder.Create(parent, "Zona norte", null).Value.Icon,
            BusinessFormFolder.Create(null, "Archivo", null).Value.ShownIcon));
        Assert.Equal(FormFolderErrors.IconInvalid, BusinessFormFolder.Create(null, "Repartos", "truck").Error);
        Assert.Equal(FormFolderErrors.IconInvalid, BusinessFormFolder.Create(parent, "Zona norte", "🚚🚚").Error);
    }

    [Fact]
    public void Renaming_moving_or_changing_the_icon_advances_the_revision_and_an_unchanged_save_does_not()
    {
        var parent = Guid.NewGuid();
        var folder = BusinessFormFolder.Create(null, "Facturación", null).Value;

        Assert.True(folder.Update(1, "Facturación", null, FormIcon.Folder).IsSuccess);
        Assert.Equal(1, folder.Revision);
        Assert.True(folder.Update(1, "Facturas", null, null).IsSuccess);
        Assert.Equal(("Facturas", 2L), (folder.Name, folder.Revision));
        Assert.True(folder.Update(2, "Facturas", null, "🧾").IsSuccess);
        Assert.Equal(("🧾", 3L), (folder.Icon, folder.Revision));
        Assert.True(folder.Update(3, "Facturas", parent, "🧾").IsSuccess);
        Assert.Equal((parent, "🧾", 4L), (folder.ParentId, folder.Icon, folder.Revision));
    }

    [Fact]
    public void An_icon_that_is_not_an_emoji_changes_nothing()
    {
        var folder = BusinessFormFolder.Create(null, "Repartos", "🚚").Value;

        Assert.Equal(FormFolderErrors.IconInvalid, folder.Update(1, "Rutas", Guid.NewGuid(), "truck").Error);
        Assert.Equal(("Repartos", (Guid?)null, "🚚", 1L), (folder.Name, folder.ParentId, folder.Icon, folder.Revision));
    }

    [Fact]
    public void A_stale_revision_changes_nothing()
    {
        var folder = BusinessFormFolder.Create(null, "Facturación", "🧾").Value;

        Assert.Equal(FormFolderErrors.RevisionConflict, folder.Update(2, "Facturas", null, "🧾").Error);
        Assert.Equal(FormFolderErrors.RevisionConflict, folder.CheckRevision(2).Error);
        Assert.Equal(("Facturación", 1L), (folder.Name, folder.Revision));
    }

    // Until the second deployment of FoldersAsMenus the previous version may still write folders below the second level: they are read
    // and written as the two levels they show.
    [Fact]
    public void The_two_levels_leave_out_what_is_below_the_second()
    {
        var menu = BusinessFormFolder.Create(null, "Archivo", null).Value;
        var group = BusinessFormFolder.Create(menu.Id, "Viejos", null).Value;
        var hidden = BusinessFormFolder.Create(group.Id, "Muy viejos", null).Value;
        var below = BusinessFormFolder.Create(hidden.Id, "Antiguos", null).Value;
        var other = BusinessFormFolder.Create(null, "Repartos", "🚚").Value;

        Assert.Equal([menu, group, other], BusinessFormFolder.TwoLevels([menu, group, hidden, below, other]));
    }
}
