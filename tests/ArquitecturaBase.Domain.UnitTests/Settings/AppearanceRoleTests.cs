using ArquitecturaBase.Domain.Settings;

namespace ArquitecturaBase.Domain.UnitTests.Settings;

public sealed class AppearanceRoleTests
{
    private static AppearancePalette SampleBrand(Dictionary<string, string> overrides) =>
        new("#2B4150", "#223340", "#F6F2E9", "#FBF7EE", "#FFC10E", overrides);

    [Fact]
    public void The_closed_list_has_sixty_unique_pieces_and_every_pair_names_a_known_color()
    {
        Assert.Equal(60, AppearanceRole.Keys.Count);
        Assert.Equal(AppearanceRole.Keys.Count, AppearanceRole.Keys.Distinct(StringComparer.Ordinal).Count());
        Assert.Empty(AppearanceRole.Keys.Intersect(AppearanceRole.BaseKeys, StringComparer.Ordinal));
        Assert.All(AppearanceRole.Pairs, pair =>
        {
            Assert.True(AppearanceRole.IsKey(pair.Foreground) || AppearanceRole.BaseKeys.Contains(pair.Foreground), pair.Foreground);
            Assert.True(AppearanceRole.IsKey(pair.Background) || AppearanceRole.BaseKeys.Contains(pair.Background), pair.Background);
            Assert.True(AppearanceRole.IsKey(pair.Foreground) || AppearanceRole.IsKey(pair.Background), pair.ToString());
            Assert.True(pair.Minimum is AppearanceRole.TextContrast or AppearanceRole.GraphicContrast, pair.ToString());
        });
    }

    [Fact]
    public void Own_colors_of_known_pieces_that_read_on_their_background_are_valid()
    {
        var palette = SampleBrand(new(StringComparer.Ordinal)
        {
            ["panelSurface"] = "#FBF9F4", ["panelSelected"] = "#ece8e0", ["secondarySurface"] = "#F6F2E9",
        });

        Assert.True(palette.IsValid);
        Assert.Empty(AppearanceRole.UnreadableKeys(palette));
    }

    [Theory]
    [InlineData("unknownPiece", "#FFFFFF")]
    [InlineData("primary", "#FFFFFF")]
    [InlineData("panelSurface", "FBF9F4")]
    [InlineData("panelSurface", "#FBF9F")]
    [InlineData("panelSurface", "#GGF9F4")]
    public void An_unknown_piece_a_basic_color_or_a_malformed_color_is_invalid(string key, string color)
    {
        var palette = SampleBrand(new(StringComparer.Ordinal) { [key] = color });

        Assert.False(palette.IsValid);
    }

    [Fact]
    public void A_piece_that_does_not_read_on_a_basic_color_is_reported()
    {
        var palette = SampleBrand(new(StringComparer.Ordinal) { ["primaryText"] = "#2B4150" });

        Assert.False(palette.IsValid);
        Assert.Equal(["primaryText"], AppearanceRole.UnreadableKeys(palette));
    }

    [Fact]
    public void When_the_text_and_its_background_are_both_own_the_text_is_reported()
    {
        var palette = SampleBrand(new(StringComparer.Ordinal) { ["chatIncoming"] = "#101010", ["chatText"] = "#121212" });

        Assert.Equal(["chatText"], AppearanceRole.UnreadableKeys(palette));
    }

    [Fact]
    public void A_pair_whose_other_side_derives_from_the_palette_is_left_to_the_screen()
    {
        // The hover row derives from the menu: the server does not repeat the derivation, the screen checks it.
        var palette = SampleBrand(new(StringComparer.Ordinal) { ["menuHover"] = "#FFFFFF" });

        Assert.True(palette.IsValid);
    }

    [Fact]
    public void A_background_against_white_is_checked_with_the_page()
    {
        var palette = SampleBrand(new(StringComparer.Ordinal) { ["links"] = "#9AB0C0", ["chart1"] = "#F0F0F0" });

        Assert.Equal(["links", "chart1"], AppearanceRole.UnreadableKeys(palette));
    }
}
