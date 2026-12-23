using ArquitecturaBase.Infrastructure.Documents.Pdf;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace ArquitecturaBase.Api.IntegrationTests.Documents;

public sealed class PdfTextLayoutTests
{
    [Theory]
    [InlineData("😀")]
    [InlineData("👍🏽")]
    [InlineData("🚧")]
    [InlineData("📸")]
    [InlineData("👩‍💻")]
    [InlineData("🇦🇷")]
    public void An_emoji_grapheme_is_drawn_as_its_real_shaped_outline_instead_of_the_primary_missing_glyph(string text)
    {
        using var primary = PdfFonts.Load(false);
        using var emojiFace = PdfFonts.LoadEmoji();
        using var font = new SKFont(emojiFace, 18);
        using var shaper = new SKShaper(emojiFace);
        var shaped = shaper.Shape(text, font);
        Assert.NotEqual(0u, Assert.Single(shaped.Codepoints));
        using var expected = new SKBitmap(96, 48);
        using var actual = new SKBitmap(96, 48);
        using var paint = new SKPaint { Color = SKColors.Black, IsAntialias = true };
        using (var canvas = new SKCanvas(expected))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawShapedText(shaper, text, 8, 32, SKTextAlign.Left, font, paint);
        }
        using var layout = new PdfTextLayout(primary, emojiFace, 18);
        using (var canvas = new SKCanvas(actual))
        {
            canvas.Clear(SKColors.White);
            layout.DrawText(canvas, text, 8, 32, paint);
        }
        Assert.Contains(expected.Pixels, pixel => pixel != SKColors.White);
        Assert.Equal(expected.Pixels, actual.Pixels);
        Assert.InRange(Math.Abs(layout.MeasureText(text) - shaped.Width), 0, 0.01f);
    }

    // Rounded to whole points, the advance of each letter made a small text about 5 % wider than its font.
    [Theory]
    [InlineData(7.5f)]
    [InlineData(9)]
    public void A_small_text_keeps_the_widths_of_its_font(float size)
    {
        const string text = "Estudio contable Vidal y Asociados, 1.234.567,89";
        using var primary = PdfFonts.Load(false);
        using var emojiFace = PdfFonts.LoadEmoji();
        using var small = new PdfTextLayout(primary, emojiFace, size);
        using var large = new PdfTextLayout(primary, emojiFace, size * 100);
        Assert.InRange(small.MeasureText(text) * 100 / large.MeasureText(text), 0.998, 1.002);
    }

    [Fact]
    public void Mixed_text_wraps_with_the_same_fonts_used_for_drawing_without_losing_graphemes()
    {
        using var primary = PdfFonts.Load(false);
        using var emojiFace = PdfFonts.LoadEmoji();
        using var layout = new PdfTextLayout(primary, emojiFace, 10);
        var text = "Revisá áéíóú ñ " + new string('W', 300) + " e\u0301 😀👍🏽🚧📸👩‍💻🇦🇷 final";
        var lines = layout.Wrap(text, 110);
        Assert.True(lines.Count > 3);
        Assert.Equal(text, string.Concat(lines));
        Assert.All(lines, line => Assert.InRange(layout.MeasureText(line), 0, 110.01f));
        Assert.All(lines, line => Assert.False(line.Length > 0 && char.IsLowSurrogate(line[0])));
        Assert.All(lines, line => Assert.False(line.EndsWith('\u200D')));
        Assert.Equal(new[] { "Primera", "", "Última" }, layout.Wrap("Primera\r\n\r\nÚltima", 200));
    }
}
