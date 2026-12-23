using System.Globalization;
using System.Security.Cryptography;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Documents;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Infrastructure.Documents.Pdf;
using ArquitecturaBase.Infrastructure.Documents.Pdf.Reports;
using SkiaSharp;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace ArquitecturaBase.Api.IntegrationTests.Documents;

/// <summary>The PDF of a report, read back from its own bytes: what it says, in which order and where.</summary>
public sealed class ReportPdfRendererTests
{
    private const double ShortSide = 595.276;
    private const double LongSide = 841.89;

    [Fact]
    public void The_sheet_says_the_brand_the_filters_the_totals_and_the_charts_it_was_given()
    {
        using var pdf = Open(ReportPdfSample.Of(12));

        var page = Assert.Single(pdf.GetPages());
        var text = TextOf(page);
        Assert.Contains("Empresa Demo", text, StringComparison.Ordinal);
        Assert.Contains("Datos del 23/12/2026, 08:40", text, StringComparison.Ordinal);
        Assert.Contains("Vendedor: Bruno Díaz, Carla Paz, Diego Luna, Elena Ríos, Fabio Sosa", text, StringComparison.Ordinal);
        Assert.Contains("Sucursal: Centro, Norte, Oeste", text, StringComparison.Ordinal);
        foreach (var total in ReportPdfSample.Of(12).Totals)
        {
            Assert.Contains(total.Title, text, StringComparison.Ordinal);
            Assert.Contains(total.Value, text, StringComparison.Ordinal);
            Assert.Contains(total.Detail!, text, StringComparison.Ordinal);
        }

        foreach (var bar in ReportPdfSample.Of(12).Charts.SelectMany(chart => chart.Bars))
        {
            Assert.Contains(bar.Label, text, StringComparison.Ordinal);
            if (bar.Size > 0) Assert.Contains(bar.Value, text, StringComparison.Ordinal);
        }

        Assert.Contains("Página 1 de 1", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(83)]
    [InlineData(400)]
    public void Every_row_is_there_once_and_in_order_with_its_headers_on_each_page(int rows)
    {
        using var pdf = Open(ReportPdfSample.Of(rows));

        var pages = pdf.GetPages().ToArray();
        var numbers = pages.SelectMany(page => WordsOf(page).Where(word => word.StartsWith("V-", StringComparison.Ordinal)));
        Assert.Equal(Enumerable.Range(1, rows).Select(ReportPdfSample.NumberOf), numbers);
        Assert.All(pages, page => Assert.All(ReportPdfSample.Columns, column => Assert.Contains(column.Title, TextOf(page), StringComparison.Ordinal)));
        Assert.All(pages, (page, index) => Assert.Contains($"Página {index + 1} de {pages.Length}", TextOf(page), StringComparison.Ordinal));
    }

    [Fact]
    public void The_sheet_stands_while_its_columns_fit_lies_down_when_they_do_not_and_grows_when_lying_is_not_enough()
    {
        using var standing = Open(ReportPdfSample.Of(40));
        using var lying = Open(ReportPdfSample.WithColumns(13, 40));
        using var larger = Open(ReportPdfSample.WithColumns(30, 40));

        Assert.All(standing.GetPages(), page => Assert.Equal((ShortSide, LongSide), (page.Width, page.Height), Close));
        Assert.All(lying.GetPages(), page => Assert.Equal((LongSide, ShortSide), (page.Width, page.Height), Close));
        // In the same proportion, so it still prints whole on an A4.
        Assert.All(larger.GetPages(), page =>
        {
            Assert.True(page.Width > LongSide);
            Assert.InRange(page.Width / page.Height, LongSide / ShortSide - .001, LongSide / ShortSide + .001);
        });
        Assert.All(larger.GetPages(), page => Assert.All(Enumerable.Range(1, 30), index => Assert.Contains(index.ToString(CultureInfo.InvariantCulture), WordsOf(page))));
    }

    [Fact]
    public void Nothing_leaves_the_margins_and_no_number_date_or_code_is_split()
    {
        foreach (var report in new[] { ReportPdfSample.Of(83), ReportPdfSample.WithColumns(13, 60), ReportPdfSample.WithColumns(30, 60) })
        {
            using var pdf = Open(report);
            var pages = pdf.GetPages().ToArray();
            Assert.All(pages, page => Assert.All(page.Letters.Where(letter => letter.Value.Trim().Length > 0), letter =>
            {
                Assert.InRange(letter.BoundingBox.Left, 35.5, page.Width - 35.5);
                Assert.InRange(letter.BoundingBox.Right, 35.5, page.Width - 35.5);
                Assert.InRange(letter.BoundingBox.Bottom, 15, page.Height - 15);
            }));
            var words = pages.SelectMany(WordsOf).ToHashSet(StringComparer.Ordinal);
            var whole = report.Table!.Rows.SelectMany(row => row.Where((_, column) => report.Table.Columns[column].Kind != ReportPdfColumnKind.Text));
            Assert.All(whole, cell => Assert.Contains(cell.Text, words));
        }
    }

    [Fact]
    public void Any_text_of_a_person_stays_inside_its_sheet()
    {
        string[] texts = ["", "Listo 😀 👩‍💻 🇦🇷", "https://example.com/" + new string('a', 300), "Primera línea\nSegunda línea", new string('W', 400), "= 1 + 1"];
        ReportPdfColumn[] columns = [new("Número", ReportPdfColumnKind.Whole), new("Una columna con un título bastante largo"), new("Notas", Strong: true)];
        var report = ReportPdfSample.Of(0);

        using var pdf = Open(report with
        {
            Title = "Un reporte con un título tan largo que no entra en un solo renglón de la hoja parada",
            Brand = report.Brand with { Name = new string('N', 200) },
            Charts = [],
            Filters = [new("Cliente", string.Join(", ", Enumerable.Repeat("Distribuidora Demo S.A.", 200))), new(new string('F', 120), "Sí")],
            Table = new(columns, [.. texts.Select((text, index) => (IReadOnlyList<ReportPdfCell>)[new(ReportPdfSample.NumberOf(index)), new(text), new(text)])]),
        });

        var pages = pdf.GetPages().ToArray();
        Assert.All(pages, page => Assert.All(page.Letters.Where(letter => letter.Value.Trim().Length > 0), letter =>
        {
            Assert.InRange(letter.BoundingBox.Left, 35, page.Width - 35);
            Assert.InRange(letter.BoundingBox.Right, 35, page.Width - 35);
        }));
        Assert.Equal(200, pages.SelectMany(WordsOf).Count(word => word == "Distribuidora"));
        // In its two columns, letter by letter: a word longer than its cell splits, it is not cut.
        Assert.Equal(800, pages.SelectMany(page => page.Letters).Count(letter => letter.Value == "W"));
    }

    [Fact]
    public void A_text_longer_than_its_cell_takes_more_lines_and_one_longer_than_the_sheet_goes_on_in_the_next()
    {
        var words = Enumerable.Range(1, 2_500).Select(index => "nota" + index.ToString(CultureInfo.InvariantCulture)).ToArray();
        ReportPdfColumn[] columns = [new("Número", ReportPdfColumnKind.Whole), new("Notas")];
        var report = ReportPdfSample.Of(0) with
        {
            Table = new(columns, [[new("V-1"), new("Una nota corta")], [new("V-2"), new(string.Join(' ', words))], [new("V-3"), new("Otra nota corta")]]),
        };

        using var pdf = Open(report);

        var pages = pdf.GetPages().ToArray();
        Assert.True(pages.Length > 2);
        var written = pages.SelectMany(WordsOf).ToArray();
        Assert.Equal(words, written.Where(word => word.StartsWith("nota", StringComparison.Ordinal) && word.Length > 4));
        Assert.Equal(new[] { "V-1", "V-2", "V-3" }, written.Where(word => word.StartsWith("V-", StringComparison.Ordinal)));
    }

    [Fact]
    public void Without_a_table_it_is_a_summary_of_one_sheet_and_a_missing_part_leaves_no_hole()
    {
        using var summary = Open(ReportPdfSample.Of(400) with { Table = null });
        using var table = Open(ReportPdfSample.Of(3) with { Filters = [], Totals = [], Charts = [] });

        var page = Assert.Single(summary.GetPages());
        Assert.Contains("Ventas por mes ($)", TextOf(page), StringComparison.Ordinal);
        Assert.DoesNotContain("Número", TextOf(page), StringComparison.Ordinal);
        var only = Assert.Single(table.GetPages());
        // The table starts right under the title: nothing keeps the place of what it does not have.
        var title = Top(only, "Ventas");
        Assert.InRange(title - Top(only, "Número"), 10, 60);
    }

    [Fact]
    public void A_long_figure_gets_smaller_until_it_fits_its_card()
    {
        var report = ReportPdfSample.Of(3);
        using var pdf = Open(report with { Totals = [.. report.Totals.Select(total => total with { Value = "$ 123.456.789.012.345,67" })] });

        var figures = pdf.GetPage(1).GetWords().Where(word => word.Text.StartsWith("123.456", StringComparison.Ordinal)).ToArray();
        Assert.Equal(4, figures.Length);
        // Each card is a quarter of the width: a figure ends before the next one starts.
        Assert.All(figures.Zip(figures.Skip(1)), pair => Assert.True(pair.First.BoundingBox.Right + 15 < pair.Second.BoundingBox.Left));
    }

    [Fact]
    public void The_preview_is_each_page_as_an_image_and_past_the_last_one_it_is_the_last()
    {
        var renderer = new SkiaReportPdfRenderer();
        var report = ReportPdfSample.Of(83);
        using var pdf = Open(report);

        var pages = Enumerable.Range(1, pdf.NumberOfPages).Select(page => renderer.RenderPage(report, page, TestContext.Current.CancellationToken)).ToArray();
        var past = renderer.RenderPage(report, 40, TestContext.Current.CancellationToken);

        Assert.Equal(Enumerable.Range(1, pdf.NumberOfPages).Select(page => (page, pdf.NumberOfPages)), pages.Select(page => (page.Page, page.Pages)));
        Assert.Equal(pages.Length, pages.Select(page => Convert.ToHexString(SHA256.HashData(page.Image))).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal((pages.Length, pages.Length), (past.Page, past.Pages));
        Assert.Equal(pages[^1].Image, past.Image);
        using var image = SKBitmap.Decode(pages[0].Image);
        Assert.InRange((double)image.Height / image.Width, LongSide / ShortSide - .01, LongSide / ShortSide + .01);
        Assert.Equal(SKColors.White, image.GetPixel(2, 2));
        Assert.Contains(image.Pixels, pixel => pixel != SKColors.White);
    }

    [Fact]
    public void A_text_cut_in_its_cell_starts_each_line_at_the_edge()
    {
        using var regular = PdfFonts.Load(bold: false);
        using var emoji = PdfFonts.LoadEmoji();
        using var letter = new PdfTextLayout(regular, emoji, 7.5f);

        // «Constructora» fits exactly, so the cut falls before the space.
        Assert.Equal(["Constructora", "Demo S.A."], letter.Lines("Constructora Demo S.A.", letter.MeasureText("Constructora")));
        Assert.Equal(["Constructora", "Demo S.A.…"], letter.Lines("Constructora Demo S.A. y otros", letter.MeasureText("Constructora"), 2));
    }

    [Theory]
    [InlineData(300, 100, false)]
    [InlineData(120, 100, true)]
    public void The_logo_takes_the_place_of_the_name_unless_it_is_not_wide(int width, int height, bool named)
    {
        var report = ReportPdfSample.Of(3);
        using var pdf = Open(report with { Brand = report.Brand with { Logo = Logo(width, height) } });

        Assert.Equal(named, TextOf(pdf.GetPage(1)).Contains("Empresa Demo", StringComparison.Ordinal));
        Assert.Single(pdf.GetPage(1).GetImages());
    }

    [Fact]
    public void A_cancelled_request_stops_drawing()
    {
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(() => new SkiaReportPdfRenderer().Render(ReportPdfSample.Of(400), cancelled.Token));
    }

    private static PdfDocument Open(ReportPdf report) =>
        PdfDocument.Open(new SkiaReportPdfRenderer().Render(report, TestContext.Current.CancellationToken));

    private static bool Close((double Width, double Height) first, (double Width, double Height) second) =>
        Math.Abs(first.Width - second.Width) < 1 && Math.Abs(first.Height - second.Height) < 1;

    private static IEnumerable<string> WordsOf(Page page) => page.GetWords().Select(word => word.Text);

    private static string TextOf(Page page) => string.Join(' ', WordsOf(page));

    private static double Top(Page page, string word) => page.GetWords().First(found => found.Text == word).BoundingBox.Top;

    private static byte[] Logo(int width, int height)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(SKColors.SeaGreen);
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
