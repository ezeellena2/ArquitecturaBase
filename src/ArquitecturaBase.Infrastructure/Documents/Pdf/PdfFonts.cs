using SkiaSharp;

namespace ArquitecturaBase.Infrastructure.Documents.Pdf;

/// <summary>The embedded fonts of every PDF of the application: a host needs none installed.</summary>
internal static class PdfFonts
{
    public static SKTypeface Load(bool bold) => Load(bold ? "PublicSans-Bold.ttf" : "PublicSans-Regular.ttf");

    public static SKTypeface LoadEmoji() => Load("NotoEmoji.ttf");

    private static SKTypeface Load(string name)
    {
        using var stream = typeof(PdfFonts).Assembly.GetManifestResourceStream("Documents.Pdf.Fonts." + name)
            ?? throw new InvalidOperationException("An embedded PDF font is missing.");
        return SKTypeface.FromStream(stream) ?? throw new InvalidOperationException("An embedded PDF font is invalid.");
    }
}
