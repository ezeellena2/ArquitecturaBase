using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Models.Documents;
using ArquitecturaBase.Domain.Results;
using ClosedXML.Excel;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Spreadsheet;

namespace ArquitecturaBase.Infrastructure.Documents.Workbooks;

internal static partial class StreamingOpenXmlWorkbookWriter
{
    private const int MeasuredRows = 200;
    private const string DefaultDecimal = "0.############################";

    public static async Task<Result<Stream>> WriteAsync(WorkbookStreamSheet sheet, CancellationToken cancellationToken)
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024,
            FileOptions.DeleteOnClose | FileOptions.Asynchronous | FileOptions.SequentialScan);
        var transferred = false;
        try
        {
            var written = await WriteArchiveAsync(stream, sheet, cancellationToken);
            if (written.IsFailure) return written.Error;
            cancellationToken.ThrowIfCancellationRequested();
            stream.Position = 0;
            transferred = true;
            return stream;
        }
        finally
        {
            if (!transferred) await stream.DisposeAsync();
        }
    }

    internal static async Task<Result> WriteArchiveAsync(Stream output, WorkbookStreamSheet sheet, CancellationToken cancellationToken)
    {
        // Opening a SpreadsheetDocument for editing uses ZIP Update mode, which retains each whole uncompressed part.
        // This workbook has fixed parts and relationships, so creation mode compresses the sheet directly into the output.
        using var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);
        var styles = new WorkbookStyles();
        using (var worksheet = archive.CreateEntry("xl/worksheets/sheet1.xml").Open())
        {
            var written = await WriteSheetAsync(worksheet, sheet, styles, cancellationToken);
            if (written.IsFailure) return written.Error;
        }

        WritePart(archive, "xl/workbook.xml", new Workbook(new BookViews(new WorkbookView()),
            new Sheets(new Sheet { Id = "rId1", SheetId = 1, Name = sheet.Name })));
        WritePart(archive, "xl/styles.xml", styles.Sheet);
        WritePart(archive, "_rels/.rels", """
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """);
        WritePart(archive, "xl/_rels/workbook.xml.rels", """
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
              <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
            </Relationships>
            """);
        WritePart(archive, "[Content_Types].xml", """
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
            </Types>
            """);
        return Result.Success();
    }

    private static void WritePart(ZipArchive archive, string path, OpenXmlElement element)
    {
        using var part = archive.CreateEntry(path).Open();
        using var writer = OpenXmlWriter.Create(part);
        writer.WriteElement(element);
    }

    private static void WritePart(ZipArchive archive, string path, string xml)
    {
        using var part = archive.CreateEntry(path).Open();
        using var writer = new StreamWriter(part, Encoding.UTF8);
        writer.Write(xml);
    }

    private static async Task<Result> WriteSheetAsync(Stream worksheet, WorkbookStreamSheet sheet, WorkbookStyles styles,
        CancellationToken cancellationToken)
    {
        // Columns precede sheetData in XLSX. Retain the same first 200 rows used to measure widths, then consume the rest once.
        var firstRows = new List<WorkbookRow>(MeasuredRows);
        await using var rows = sheet.Rows.GetAsyncEnumerator(cancellationToken);
        while (firstRows.Count < MeasuredRows && await rows.MoveNextAsync())
        {
            if (rows.Current.IsFailure) return Result.Failure(rows.Current.Error);
            firstRows.Add(rows.Current.Value);
        }
        var columns = ColumnWidths(sheet, firstRows);
        using var writer = OpenXmlWriter.Create(worksheet);
        writer.WriteStartElement(new Worksheet());
        writer.WriteElement(new SheetViews(new SheetView(new Pane
        {
            VerticalSplit = 1,
            TopLeftCell = "A2",
            ActivePane = PaneValues.BottomLeft,
            State = PaneStateValues.Frozen,
        }) { WorkbookViewId = 0 }));
        if (columns.HasChildren) writer.WriteElement(columns);
        writer.WriteStartElement(new SheetData());
        WriteHeader(writer, sheet.Headers);
        uint number = 2;
        foreach (var row in firstRows) WriteRow(writer, sheet, styles, row, number++, cancellationToken);
        if (firstRows.Count == MeasuredRows)
        {
            while (await rows.MoveNextAsync())
            {
                if (rows.Current.IsFailure) return Result.Failure(rows.Current.Error);
                WriteRow(writer, sheet, styles, rows.Current.Value, number++, cancellationToken);
            }
        }
        writer.WriteEndElement();
        if (number > 2 && sheet.Headers.Count > 0)
            writer.WriteElement(new AutoFilter { Reference = "A1:" + CellReference(sheet.Headers.Count - 1, number - 1) });
        writer.WriteEndElement();
        return Result.Success();
    }

    private static void WriteHeader(OpenXmlWriter writer, IReadOnlyList<string> headers)
    {
        writer.WriteStartElement(new Row { RowIndex = 1, StyleIndex = WorkbookStyles.HeaderRow, CustomFormat = true });
        for (var column = 0; column < headers.Count; column++)
            writer.WriteElement(TextCell(CellReference(column, 1), WorkbookStyles.Header, headers[column]));
        writer.WriteEndElement();
    }

    private static void WriteRow(OpenXmlWriter writer, WorkbookStreamSheet sheet, WorkbookStyles styles, WorkbookRow row,
        uint number, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var border = row.GroupStart && number > 2;
        writer.WriteStartElement(new Row { RowIndex = number });
        for (var column = 0; column < row.Cells.Count; column++)
        {
            var source = row.Cells[column];
            if (source.Value is null && !border) continue;
            var reference = CellReference(column, number);
            var style = styles.For(source.Value is null ? null : Format(source, sheet), border, sheet.DatesToTheLeft && source.Value is DateTime);
            var value = XLCellValue.FromObject(source.Value, CultureInfo.InvariantCulture);
            writer.WriteElement(value.Type switch
            {
                XLDataType.Blank => new Cell { CellReference = reference, StyleIndex = style },
                XLDataType.Text => TextCell(reference, style, value.GetText()),
                XLDataType.Boolean => new Cell(new CellValue(value.GetBoolean() ? "1" : "0"))
                    { CellReference = reference, StyleIndex = style, DataType = CellValues.Boolean },
                _ => new Cell(new CellValue(value.GetUnifiedNumber().ToString("G15", CultureInfo.InvariantCulture)))
                    { CellReference = reference, StyleIndex = style, DataType = CellValues.Number },
            });
        }
        writer.WriteEndElement();
    }

    private static Cell TextCell(string reference, uint style, string value) => new(
        new InlineString(new Text(EncodeText(value)) { Space = SpaceProcessingModeValues.Preserve }))
        { CellReference = reference, StyleIndex = style, DataType = CellValues.InlineString };

    private static string EncodeText(string value) => EscapedText().Replace(value, match => match.Length == 1
        ? "_x" + ((int)match.Value[0]).ToString("X4", CultureInfo.InvariantCulture) + "_"
        : "_x005F_" + match.Value[1..]);

    [GeneratedRegex(@"_x[0-9a-fA-F]{4}_|[\x00-\x08\x0B-\x0C\x0E-\x1F\uFFFE\uFFFF]")]
    private static partial Regex EscapedText();

    private static string CellReference(int column, uint row)
    {
        Span<char> letters = stackalloc char[3];
        var start = letters.Length;
        for (var index = column + 1; index > 0; index = (index - 1) / 26)
            letters[--start] = (char)('A' + (index - 1) % 26);
        return string.Concat(letters[start..], row.ToString(CultureInfo.InvariantCulture));
    }

    private static Columns ColumnWidths(WorkbookStreamSheet sheet, IReadOnlyList<WorkbookRow> rows)
    {
        var widths = sheet.Headers.Select(header => Length(header) + 3d).ToArray();
        foreach (var row in rows)
            for (var column = 0; column < Math.Min(widths.Length, row.Cells.Count); column++)
                widths[column] = Math.Max(widths[column], Length(row.Cells[column], sheet));
        var columns = new Columns();
        for (var index = 0; index < widths.Length; index++)
            columns.Append(new Column { Min = (uint)index + 1, Max = (uint)index + 1, Width = Math.Clamp(widths[index] + 1, 8, 60), CustomWidth = true });
        return columns;
    }

    private static int Length(WorkbookCell cell, WorkbookStreamSheet sheet) => cell.Value switch
    {
        null => 0,
        string text => Length(text),
        DateTime => (cell.Format ?? (cell.Kind == "dateTime" ? sheet.DateTimeFormat : sheet.DateFormat)).Length,
        bool => 5,
        IFormattable number => number.ToString(null, CultureInfo.InvariantCulture).Length + 2,
        var value => value.ToString()?.Length ?? 0,
    };

    private static int Length(string text) => text.Split('\n').Max(line => line.Length);

    private static string? Format(WorkbookCell cell, WorkbookStreamSheet sheet) => cell.Format ?? cell.Kind switch
    {
        "date" => sheet.DateFormat,
        "dateTime" => sheet.DateTimeFormat,
        "decimal" => DefaultDecimal,
        _ => null,
    };

    private sealed class WorkbookStyles
    {
        internal const uint HeaderRow = 1;
        internal const uint Header = 2;
        private readonly Dictionary<string, uint> formats = new(StringComparer.Ordinal);
        private readonly Dictionary<(uint Format, bool Border, bool Left), uint> indices = new() { [(0, false, false)] = 0 };
        private readonly NumberingFormats numbers = new();
        private readonly CellFormats cells = new(new CellFormat(), new CellFormat { FontId = 1, ApplyFont = true },
            new CellFormat { FontId = 1, FillId = 2, ApplyFont = true, ApplyFill = true });

        internal Stylesheet Sheet => new(numbers,
            new Fonts(DefaultFont(), new Font(new Bold(), new FontSize { Val = 11 }, new FontName { Val = "Calibri" })),
            new Fills(new Fill(new PatternFill { PatternType = PatternValues.None }),
                new Fill(new PatternFill { PatternType = PatternValues.Gray125 }),
                new Fill(new PatternFill(new ForegroundColor { Rgb = "FFDFE8D9" }) { PatternType = PatternValues.Solid })),
            new Borders(DefaultBorder(new TopBorder()), DefaultBorder(new TopBorder(new Color { Rgb = "FF879786" }) { Style = BorderStyleValues.Thin })),
            new CellStyleFormats(new CellFormat()), cells,
            new CellStyles(new CellStyle { Name = "Normal", FormatId = 0, BuiltinId = 0 }));

        internal uint For(string? format, bool border, bool left)
        {
            var number = Number(format);
            if (indices.TryGetValue((number, border, left), out var index)) return index;
            index = (uint)cells.ChildElements.Count;
            var cell = new CellFormat { NumberFormatId = number, ApplyNumberFormat = number != 0, BorderId = border ? 1U : 0U, ApplyBorder = border };
            if (left) (cell.Alignment, cell.ApplyAlignment) = (new Alignment { Horizontal = HorizontalAlignmentValues.Left }, true);
            cells.Append(cell);
            indices.Add((number, border, left), index);
            return index;
        }

        private uint Number(string? format)
        {
            if (format is null) return 0;
            if (formats.TryGetValue(format, out var number)) return number;
            number = 164 + (uint)formats.Count;
            formats.Add(format, number);
            numbers.Append(new NumberingFormat { NumberFormatId = number, FormatCode = format });
            return number;
        }

        private static Font DefaultFont() => new(new FontSize { Val = 11 }, new FontName { Val = "Calibri" });
        private static Border DefaultBorder(TopBorder top) => new(new LeftBorder(), new RightBorder(), top, new BottomBorder(), new DiagonalBorder());
    }
}
