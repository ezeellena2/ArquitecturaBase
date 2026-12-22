using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Domain.UnitTests.Modules.BusinessForms;

// IW1-B: the icon of a folder, a form or a catalog is one emoji, the same in the app and in WhatsApp.
public sealed class FormIconTests
{
    [Theory]
    [InlineData("🌧️")]
    [InlineData("🚜")]
    [InlineData("✉️")]
    [InlineData("⚖️")]
    [InlineData("☕")]
    [InlineData("✅")]
    [InlineData("↔️")]
    [InlineData("‼️")]
    [InlineData("1️⃣")]
    [InlineData("🧑‍🍳")]
    [InlineData("🇦🇷")]
    [InlineData("👍🏽")]
    [InlineData(FormIcon.Folder)]
    public void One_emoji_is_valid(string icon) => Assert.True(FormIcon.IsValid(icon));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a")]
    [InlineData("7")]
    [InlineData("ñ")]
    [InlineData("truck")]
    [InlineData("→")]
    [InlineData("🚜🚜")]
    [InlineData("🚜 ")]
    [InlineData("a\uFE0F")]
    [InlineData("\uFE0F")]
    [InlineData("a\u20E3")]
    [InlineData("\uD83D")]
    public void Anything_else_is_not(string? icon) => Assert.False(FormIcon.IsValid(icon));

    [Fact]
    public void A_form_and_a_catalog_change_their_icon_against_the_one_that_was_read_without_touching_their_revision()
    {
        var form = BusinessFormDefinition.Create();
        var name = new Dictionary<string, string> { ["es"] = "Lotes" };
        var catalog = BusinessFormCatalog.CreateManual("es", name, name);

        Assert.True(form.ChangeIcon(null, "🌧️").IsSuccess);
        Assert.True(catalog.ChangeIcon(null, "🌾").IsSuccess);
        Assert.Equal(("🌧️", 1L, "🌾", 1L), (form.Icon, form.Revision, catalog.Icon, catalog.Revision));
        Assert.Equal(FormIconErrors.Changed, form.ChangeIcon(null, "🚜").Error);
        Assert.Equal(FormIconErrors.Invalid, form.ChangeIcon("🌧️", "tractor").Error);
        Assert.Equal("🌧️", form.Icon);
        Assert.True(form.ChangeIcon("🌧️", null).IsSuccess);
        Assert.Null(form.Icon);
    }
}
