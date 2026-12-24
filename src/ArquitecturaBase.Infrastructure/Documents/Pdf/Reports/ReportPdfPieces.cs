using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Settings;
using SkiaSharp;

namespace ArquitecturaBase.Infrastructure.Documents.Pdf.Reports;

/// <summary>The letters, the colors and the logo of a report. Every tint comes from the two colors of the installation.</summary>
internal sealed class ReportPdfPieces : IDisposable
{
    private const string InkColor = "#1E2B21";
    private const string White = "#FFFFFF";

    // A logo larger than this adds weight to the file and nothing to the paper.
    private const int LogoPixels = 600;

    private readonly SKTypeface regular = PdfFonts.Load(bold: false);
    private readonly SKTypeface bold = PdfFonts.Load(bold: true);
    private readonly SKTypeface emoji = PdfFonts.LoadEmoji();
    private readonly List<IDisposable> owned = [];

    public ReportPdfPieces(ReportPdfBrand brand)
    {
        Small = Letter(regular, 7.5f);
        SmallStrong = Letter(bold, 7.5f);
        Tiny = Letter(regular, 6.2f);
        Body = Letter(regular, 9);
        Name = Letter(bold, 9.5f);
        Title = Letter(bold, 20);
        Figures = [Letter(bold, 13), Letter(bold, 11), Letter(bold, 9), Letter(bold, 7.5f), Letter(bold, 6)];
        CompactFigures = [.. Figures.Skip(1)];
        var bar = SKColor.Parse(brand.BarColor);
        Ink = Paint(SKColor.Parse(InkColor));
        Muted = Paint(SKColor.Parse("#48594D"));
        Bar = Paint(bar);
        Rest = Paint(SKColor.Parse("#8A968D"));
        Marked = Paint(SKColor.Parse("#AD3443"));
        Stripes = Paint(SKColors.White.WithAlpha(128));
        Stripes.StrokeWidth = 1.1f;
        Track = Paint(Lighten(bar, .85f));
        Header = Paint(SKColor.Parse(brand.HeaderColor));
        HeaderInk = Paint(SKColor.Parse(AppearancePalette.ContrastRatio(White, brand.HeaderColor)
            > AppearancePalette.ContrastRatio(InkColor, brand.HeaderColor) ? White : InkColor));
        Line = Paint(Lighten(bar, .72f));
        Line.Style = SKPaintStyle.Stroke;
        Line.StrokeWidth = .7f;
        Success = Paint(SKColor.Parse("#15553E"));
        Warning = Paint(SKColor.Parse("#725418"));
        Danger = Paint(SKColor.Parse("#922B38"));
        Logo = brand.Logo is null ? null : Own(ReadLogo(brand.Logo));
    }

    /// <summary>The table and the charts.</summary>
    public PdfTextLayout Small { get; }
    public PdfTextLayout SmallStrong { get; }

    /// <summary>Over and under a bar.</summary>
    public PdfTextLayout Tiny { get; }
    public PdfTextLayout Body { get; }
    public PdfTextLayout Name { get; }
    public PdfTextLayout Title { get; }

    /// <summary>The figure of a total, from the largest size: it takes the first one that fits.</summary>
    public IReadOnlyList<PdfTextLayout> Figures { get; }
    public IReadOnlyList<PdfTextLayout> CompactFigures { get; }

    public SKPaint Ink { get; }
    public SKPaint Muted { get; }
    public SKPaint Bar { get; }
    public SKPaint Rest { get; }

    /// <summary>What stands out of a bar, always with its stripes: the red alone is not told from the green by everyone, nor on a paper without colors.</summary>
    public SKPaint Marked { get; }
    public SKPaint Stripes { get; }
    public SKPaint Track { get; }
    public SKPaint Header { get; }
    public SKPaint HeaderInk { get; }
    public SKPaint Line { get; }
    private SKPaint Success { get; }
    private SKPaint Warning { get; }
    private SKPaint Danger { get; }
    public SKImage? Logo { get; }

    public SKPaint Of(ReportTone tone) => tone switch
    {
        ReportTone.Success => Success,
        ReportTone.Warning => Warning,
        ReportTone.Danger => Danger,
        ReportTone.Muted => Muted,
        _ => Ink,
    };

    private PdfTextLayout Letter(SKTypeface face, float size)
    {
        var letter = new PdfTextLayout(face, emoji, size);
        owned.Add(letter);
        return letter;
    }

    private SKPaint Paint(SKColor color)
    {
        var paint = new SKPaint { Color = color, IsAntialias = true };
        owned.Add(paint);
        return paint;
    }

    private SKImage? Own(SKImage? image)
    {
        if (image is not null) owned.Add(image);
        return image;
    }

    private static SKColor Lighten(SKColor color, float amount)
    {
        byte Channel(byte value) => (byte)MathF.Round(value + (byte.MaxValue - value) * amount);
        return new(Channel(color.Red), Channel(color.Green), Channel(color.Blue));
    }

    // A logo that cannot be read leaves the name, as when there is none.
    private static SKImage? ReadLogo(byte[] content)
    {
        var image = SKImage.FromEncodedData(content);
        if (image is null || image.Width <= LogoPixels) return image;
        using (image)
        {
            var size = new SKImageInfo(LogoPixels, Math.Max(1, image.Height * LogoPixels / image.Width));
            using var surface = SKSurface.Create(size);
            surface.Canvas.Clear(SKColors.Transparent);
            surface.Canvas.DrawImage(image, SKRect.Create(size.Width, size.Height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
            return surface.Snapshot();
        }
    }

    public void Dispose()
    {
        foreach (var piece in owned) piece.Dispose();
        regular.Dispose();
        bold.Dispose();
        emoji.Dispose();
    }
}
