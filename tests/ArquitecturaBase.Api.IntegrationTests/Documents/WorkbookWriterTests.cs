using System.Globalization;
using System.Runtime.CompilerServices;
using ArquitecturaBase.Application.Models.Documents;
using ArquitecturaBase.Infrastructure.Documents.Workbooks;
using ArquitecturaBase.Domain.Results;
using ClosedXML.Excel;

namespace ArquitecturaBase.Api.IntegrationTests.Documents;

public sealed class WorkbookWriterTests(ITestOutputHelper output)
{
    [Fact]
    public async Task The_zip_receives_compressed_worksheet_data_before_all_rows_are_read()
    {
        using var archiveStream = new MemoryStream();
        var ct = TestContext.Current.CancellationToken;
        var result = await StreamingOpenXmlWorkbookWriter.WriteArchiveAsync(archiveStream,
            new(["Text"], ManyRows(archiveStream, ct), "Responses", "dd/mm/yyyy", "dd/mm/yyyy h:mm"), ct);

        Assert.True(result.IsSuccess);
        archiveStream.Position = 0;
        using var workbook = new XLWorkbook(archiveStream);
        Assert.Equal(3_001, workbook.Worksheet(1).LastRowUsed()!.RowNumber());
    }

    private static async IAsyncEnumerable<Result<WorkbookRow>> ManyRows(MemoryStream archiveStream,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await Task.Yield();
        for (var index = 0; index < 3_000; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (index == 2_500) Assert.True(archiveStream.Length > 4096, "Worksheet bytes must reach the output before the last row.");
            yield return new WorkbookRow([new("text", Guid.NewGuid().ToString("N"))], false);
        }
    }

    // A date is a number for Excel, which puts it to the right, against the column that follows. A report asks for them to the left, as its screen shows them.
    [Theory]
    [InlineData(true, XLAlignmentHorizontalValues.Left)]
    [InlineData(false, XLAlignmentHorizontalValues.General)]
    public async Task The_dates_go_to_the_left_only_when_the_sheet_asks_for_it(bool left, XLAlignmentHorizontalValues expected)
    {
        var ct = TestContext.Current.CancellationToken;
        var day = new DateTime(2026, 12, 23, 8, 40, 0);
        WorkbookRow[] rows = [new([new("date", day), new("dateTime", day), new("decimal", 1_234.5m, "#,##0.00"), new("text", "Centro")], false),
            new([new("date", day), new("dateTime", day), new("decimal", 2m, "#,##0.00"), new("text", "Norte")], true)];
        using var archive = new MemoryStream();

        await StreamingOpenXmlWorkbookWriter.WriteArchiveAsync(archive, new(["Day", "Moment", "Amount", "Text"],
            rows.Select(Result.Success).ToAsyncEnumerable(), "Report", "dd/mm/yyyy", "dd/mm/yyyy\", \"h:mm") { DatesToTheLeft = left }, ct);

        archive.Position = 0;
        using var workbook = new XLWorkbook(archive);
        var sheet = workbook.Worksheet(1);
        foreach (var row in new[] { 2, 3 })
        {
            Assert.Equal([expected, expected, XLAlignmentHorizontalValues.General, XLAlignmentHorizontalValues.General],
                Enumerable.Range(1, 4).Select(column => sheet.Cell(row, column).Style.Alignment.Horizontal));
            Assert.Equal((day, "dd/mm/yyyy"), (sheet.Cell(row, 1).GetDateTime(), sheet.Cell(row, 1).Style.NumberFormat.Format));
        }

        // The line above a group stays with them.
        Assert.Equal(XLBorderStyleValues.Thin, sheet.Cell(3, 1).Style.Border.TopBorder);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Workbook_keeps_text_literal_and_never_converts_a_supplied_formula_to_an_executable_formula(bool streamed)
    {
        await using var stream = await WriteAsync(streamed, new([new(["Text", "Empty", "Missing", "False", "Zero"],
            [new WorkbookCell[] { new("text", "=HYPERLINK(\"https://example.invalid\")"), new("text", null), new("text", "—"), new("boolean", false), new("decimal", 0m) }], "Responses")]), TestContext.Current.CancellationToken);
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);
        Assert.False(sheet.Cell(2, 1).HasFormula);
        Assert.Equal("=HYPERLINK(\"https://example.invalid\")", sheet.Cell(2, 1).GetString());
        Assert.True(sheet.Cell(2, 2).IsEmpty());
        Assert.Equal("—", sheet.Cell(2, 3).GetString());
        Assert.False(sheet.Cell(2, 4).GetBoolean());
        Assert.Equal(0d, sheet.Cell(2, 5).GetDouble());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Workbook_catalog_values_are_numeric_or_dates_and_eighteen_digits_have_Excel_number_precision(bool streamed)
    {
        const decimal integer = 123456789012345678m;
        const decimal fraction = 0.1234567890123456789012345678m;
        var date = new DateTime(2026, 10, 8);
        await using var stream = await WriteAsync(streamed, new([new(["Integer", "Decimal", "Date"],
            [new WorkbookCell[] { new("integer", (long)integer), new("decimal", fraction), new("date", date) }], "Values")]), TestContext.Current.CancellationToken);
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);
        var number = sheet.Cell(2, 1).CachedValue.GetNumber();
        output.WriteLine("Captured canonical integer: " + integer.ToString(CultureInfo.InvariantCulture));
        output.WriteLine("XLSX numeric value: " + number.ToString("R", CultureInfo.InvariantCulture));
        output.WriteLine("Captured canonical decimal: " + fraction.ToString(CultureInfo.InvariantCulture));
        output.WriteLine("XLSX numeric decimal: " + sheet.Cell(2, 2).CachedValue.GetNumber().ToString("R", CultureInfo.InvariantCulture));
        Assert.Equal(XLDataType.Number, sheet.Cell(2, 1).DataType);
        Assert.Equal(123456789012346000d, number);
        Assert.NotEqual(integer.ToString(CultureInfo.InvariantCulture), number.ToString("0", CultureInfo.InvariantCulture));
        Assert.Equal(XLDataType.Number, sheet.Cell(2, 2).DataType);
        Assert.Equal(0.123456789012346d, sheet.Cell(2, 2).CachedValue.GetNumber());
        Assert.Equal(XLDataType.DateTime, sheet.Cell(2, 3).DataType);
        Assert.Equal(date, sheet.Cell(2, 3).GetDateTime());

    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Workbook_cells_keep_their_own_number_format(bool streamed)
    {
        await using var stream = await WriteAsync(streamed, new([new(["Integer", "Decimal", "Whole", "Date", "Plain"],
            [new WorkbookCell[] { new("integer", 1234567L, "#,##0"), new("decimal", 1234.5m, "#,##0.0"), new("decimal", 1500m, "#,##0"),
                new("date", new DateTime(2026, 10, 22), "dd/mm/yyyy"), new("decimal", 0.5m) }], "Options")]), TestContext.Current.CancellationToken);
        using var workbook = new XLWorkbook(stream);
        var cells = workbook.Worksheet(1).Row(2).Cells(1, 5).ToArray();
        Assert.Equal(["#,##0", "#,##0.0", "#,##0", "dd/mm/yyyy", "0.############################"], cells.Select(cell => cell.Style.NumberFormat.Format));
        Assert.Equal([XLDataType.Number, XLDataType.Number, XLDataType.Number, XLDataType.DateTime, XLDataType.Number], cells.Select(cell => cell.DataType));
        // Excel shows the separators of whoever opens it; a whole decimal has no trailing comma.
        var spanish = CultureInfo.GetCultureInfo("es-AR");
        Assert.Equal(["1.234.567", "1.234,5", "1.500", "22/10/2026"], cells.Take(4).Select(cell => cell.GetFormattedString(spanish)));
        Assert.Equal(["1,234,567", "1,234.5", "1,500"], cells.Take(3).Select(cell => cell.GetFormattedString(CultureInfo.GetCultureInfo("en-US"))));
    }
    [Fact]
    public void Several_sheets_keep_their_order_names_bold_headers_and_typed_cells()
    {
        var bytes = new ClosedXmlWorkbookWriter().Write(new([
            new(["Número", "Artículos"], [new WorkbookCell[] { new("text", "T-000001"), new("integer", 2L) }], "Respuestas"),
            new(["Número", "Ítem", "Cantidad"], [new WorkbookCell[] { new("text", "T-000001"), new("integer", 1L), new("decimal", 200.5m) }], "Artículos")]),
            TestContext.Current.CancellationToken);
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        Assert.Equal(["Respuestas", "Artículos"], workbook.Worksheets.Select(sheet => sheet.Name));
        var items = workbook.Worksheet("Artículos");
        Assert.Equal("Ítem", items.Cell(1, 2).GetString());
        Assert.True(items.Cell(1, 2).Style.Font.Bold);
        Assert.Equal(XLDataType.Number, items.Cell(2, 2).DataType);
        Assert.Equal(200.5m, items.Cell(2, 3).GetValue<decimal>());
        Assert.Equal(2, workbook.Worksheet("Respuestas").Cell(2, 2).GetValue<int>());
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_header_takes_the_tone_of_the_sheet_and_each_column_fits_what_it_holds_within_a_limit(bool streamed)
    {
        await using var stream = await WriteAsync(streamed, new([new(["N°", "Cargó", "Observación"],
            [new WorkbookCell[] { new("text", "T-000001"), new("text", "Ezequiel Ellena Hotmail - User"), new("text", new string('x', 300)) }], "Respuestas")]),
            TestContext.Current.CancellationToken);
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);
        Assert.All(sheet.Row(1).Cells(1, 3), cell =>
        {
            Assert.True(cell.Style.Font.Bold);
            Assert.Equal(XLColor.FromArgb(0xDF, 0xE8, 0xD9), cell.Style.Fill.BackgroundColor);
        });
        // A short number is narrower than a name, which fits whole; a long text stops at the limit and stays in its cell.
        Assert.True(sheet.Column(1).Width < sheet.Column(2).Width);
        Assert.True(sheet.Column(2).Width >= "Ezequiel Ellena Hotmail - User".Length);
        Assert.InRange(sheet.Column(3).Width, 59, 61);
        Assert.Equal(new string('x', 300), sheet.Cell(2, 3).GetString());
        Assert.Equal(1, sheet.SheetView.SplitRow);
        Assert.NotNull(sheet.AutoFilter.Range);
    }
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Each_group_starts_with_a_line_and_dates_take_the_formats_of_the_sheet(bool streamed)
    {
        var received = new DateTime(2026, 11, 9, 15, 42, 0);
        await using var stream = await WriteAsync(streamed, new([new(["N°", "Recibida", "Vence", "Ítem"],
            [
                new WorkbookCell[] { new("text", "RMP-000002"), new("dateTime", received), new("date", new DateTime(2026, 11, 30)), new("integer", 1L) },
                new WorkbookCell[] { new("text", "RMP-000002"), new("dateTime", received), new("date", new DateTime(2026, 11, 30)), new("integer", 2L) },
                new WorkbookCell[] { new("text", "RMP-000001"), new("dateTime", received.AddMinutes(-14)), new("date", new DateTime(2026, 11, 30), "yyyy"), new("integer", 1L) },
            ], "Respuestas", GroupStarts: [0, 2], DateFormat: "dd/mm/yyyy", DateTimeFormat: "dd/mm/yyyy\", \"h:mm")]),
            TestContext.Current.CancellationToken);
        using var workbook = new XLWorkbook(stream);
        var sheet = workbook.Worksheet(1);
        // The second response starts on row 4; the second item of the first one keeps the usual grid.
        Assert.All(sheet.Row(4).Cells(1, 4), cell => Assert.Equal(XLBorderStyleValues.Thin, cell.Style.Border.TopBorder));
        Assert.All(sheet.Row(3).Cells(1, 4), cell => Assert.Equal(XLBorderStyleValues.None, cell.Style.Border.TopBorder));
        Assert.Equal("dd/mm/yyyy\", \"h:mm", sheet.Cell(2, 2).Style.DateFormat.Format);
        Assert.Equal("dd/mm/yyyy", sheet.Cell(2, 3).Style.DateFormat.Format);
        // A cell with its own format keeps it.
        Assert.Equal("yyyy", sheet.Cell(4, 3).Style.NumberFormat.Format);
    }
    [Theory]
    [InlineData(false, "es-AR", "dd/mm/yyyy", "dd/mm/yyyy\", \"h:mm", "03/11/2026", "09/11/2026, 15:42")]
    [InlineData(true, "es-AR", "dd/mm/yyyy", "dd/mm/yyyy\", \"h:mm", "03/11/2026", "09/11/2026, 15:42")]
    [InlineData(false, "en-US", "mm/dd/yyyy", "mm/dd/yyyy\", \"h:mm AM/PM", "11/03/2026", "11/09/2026, 3:42 PM")]
    [InlineData(true, "en-US", "mm/dd/yyyy", "mm/dd/yyyy\", \"h:mm AM/PM", "11/03/2026", "11/09/2026, 3:42 PM")]
    public async Task Dates_read_with_numbers_only_and_the_hour_after_a_comma(bool streamed, string culture, string dateFormat, string dateTimeFormat, string day, string moment)
    {
        await using var stream = await WriteAsync(streamed, new([new(["Recibida", "Vence"],
            [new WorkbookCell[] { new("dateTime", new DateTime(2026, 11, 9, 15, 42, 0)), new("date", new DateTime(2026, 11, 3)) }],
            "Respuestas", DateFormat: dateFormat, DateTimeFormat: dateTimeFormat)]), TestContext.Current.CancellationToken);
        using var workbook = new XLWorkbook(stream);
        var row = workbook.Worksheet(1).Row(2);
        // Two digits for the day and the month, in the order of the language, as the app writes them.
        Assert.Equal(moment, row.Cell(1).GetFormattedString(CultureInfo.GetCultureInfo(culture)));
        Assert.Equal(day, row.Cell(2).GetFormattedString(CultureInfo.GetCultureInfo(culture)));
    }
    private static async Task<Stream> WriteAsync(bool streamed, WorkbookRequest request, CancellationToken cancellationToken)
    {
        var writer = new ClosedXmlWorkbookWriter();
        if (!streamed) return new MemoryStream(writer.Write(request, cancellationToken));
        var sheet = Assert.Single(request.Sheets);
        var result = await writer.WriteStreamAsync(new(sheet.Headers, StreamRows(sheet, cancellationToken), sheet.Name,
            sheet.DateFormat ?? "yyyy-mm-dd", sheet.DateTimeFormat ?? "yyyy-mm-dd hh:mm:ss"), cancellationToken);
        Assert.True(result.IsSuccess);
        return Assert.IsType<FileStream>(result.Value);
    }

    private static async IAsyncEnumerable<Result<WorkbookRow>> StreamRows(WorkbookSheet sheet,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var index = 0; index < sheet.Rows.Count; index++)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();
            yield return new WorkbookRow(sheet.Rows[index], sheet.GroupStarts?.Contains(index) == true);
        }
    }
}
