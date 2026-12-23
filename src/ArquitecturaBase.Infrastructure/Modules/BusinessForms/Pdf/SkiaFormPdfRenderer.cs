using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Infrastructure.Documents.Pdf;
using SkiaSharp;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Pdf;

internal sealed class SkiaFormPdfRenderer(IFormFileReader references, IStoredFileReader files, IPrivateFileStore store) : IFormPdfRenderer
{
    public async Task<byte[]> RenderAsync(FormPdfRenderRequest request, string culture, bool preview, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var snapshot = request.Snapshot;
        var response = request.Response;
        if (culture is not ("es" or "en") || !snapshot.Cultures.Contains(culture) || !snapshot.Design.Name.ContainsKey(culture))
            throw new InvalidOperationException("The PDF culture is not complete in its fixed snapshot.");
        if (!preview && snapshot.Decision?.Decision != "Approved")
            throw new InvalidOperationException("An issued form PDF requires its confirmed approval.");
        using var regular = PdfFonts.Load(false);
        using var bold = PdfFonts.Load(true);
        using var emoji = PdfFonts.LoadEmoji();
        using var layout = new DocumentLayout(request, culture, preview, regular, bold, emoji, cancellationToken);
        var record = response.Record;
        var schema = JsonSerializer.Deserialize<FormVersionSchema>(record.SchemaJson, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The PDF response schema is invalid.");
        using var values = JsonDocument.Parse(record.ValuesJson);
        var answers = values.RootElement.EnumerateArray().ToDictionary(value => value.GetProperty("fieldId").GetGuid(), value => value.GetProperty("value"));
        var selected = snapshot.Design.QuestionIds.ToHashSet();
        // RE1-A: what external actions returned goes above the answers, a zone each under the action's name.
        foreach (var result in request.Results)
        {
            layout.WriteSection(result.Name);
            foreach (var value in result.Values) layout.WriteField(value.Label, ResultValue(value, culture));
            layout.Space(14);
        }
        // A question of the block of rows goes only in its table, even when an old design chose it apart.
        foreach (var question in schema.Questions.Where(question => selected.Contains(question.FieldId) && question.Repeated != true))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var label = question.Label[culture];
            if (question.Type == "group")
            {
                var table = Table(question, schema, answers, culture, record);
                if (table.Rows.Count == 0) layout.WriteField(label, FormPdfTexts.Get("NoAnswer", culture));
                else layout.WriteTable(table);
                continue;
            }
            var attached = (record.Files ?? []).Where(file => file.FieldId == question.FieldId).OrderBy(file => file.Position).ToArray();
            if (question.Type == "photo" && snapshot.Design.IncludePhotos && attached.Length > 0)
            {
                layout.WriteField(label, "");
                for (var index = 0; index < attached.Length; index++)
                {
                    if (preview)
                    {
                        layout.WritePhoto(null, index, attached.Length);
                        continue;
                    }
                    var reference = await references.FindAsync(record.RecordId, attached[index].FileId, cancellationToken);
                    if (reference?.IsPhoto != true)
                        throw new InvalidOperationException("The PDF photo does not belong to its response.");
                    var file = await files.FindAsync(attached[index].FileId, cancellationToken);
                    if (file?.ThumbnailKey is not string key)
                        throw new FileNotFoundException("The private photo thumbnail is missing.");
                    await using var content = await store.OpenReadAsync(key, cancellationToken)
                        ?? throw new FileNotFoundException("The private photo thumbnail is missing.");
                    using var bitmap = SKBitmap.Decode(content) ?? throw new InvalidOperationException("The private photo thumbnail is invalid.");
                    using var image = SKImage.FromBitmap(bitmap);
                    layout.WritePhoto(image, index, attached.Length);
                }
                layout.EndPhotos();
            }
            else if (question.Type == "photo")
                layout.WriteField(label, attached.Length == 0 ? FormPdfTexts.Get("NoFiles", culture) : FormPdfTexts.Format(attached.Length == 1 ? "PhotoCountOne" : "PhotoCountMany", culture, attached.Length));
            else if (question.Type == "document")
                layout.WriteField(label, attached.Length == 0 ? FormPdfTexts.Get("NoFiles", culture) : string.Join("\n", attached.Select(file => file.Name)));
            else if (question.Type == "location" && answers.TryGetValue(question.FieldId, out var point))
            {
                // UB4-A: the point and «Ver en el mapa» as a link of the PDF.
                var location = new StructuredRecordLocationValue(point.GetProperty("latitude").GetDecimal(), point.GetProperty("longitude").GetDecimal());
                layout.WriteField(label, location.Coordinates(), (FormPdfTexts.Get("ViewOnMap", culture), location.MapUrl()));
            }
            else if (answers.TryGetValue(question.FieldId, out var answer))
                foreach (var (name, value) in Fields(question, answer, culture, record)) layout.WriteField(name, value);
            else
                layout.WriteField(label, FormPdfTexts.Get("NoAnswer", culture));
        }
        layout.WriteApproval();
        var footer = snapshot.Design.Footer?.GetValueOrDefault(culture);
        if (!string.IsNullOrEmpty(footer))
            layout.WriteFooter(footer);
        return layout.Finish();
    }

    /// <summary>
    /// The items of the block in a table: a column per question of the block in its version and, right after a catalog question, one
    /// per datum its items sealed («Pregunta · Dato», R4); the numbers to the right, each cell with the catalog references of its own
    /// item and empty where the item left the question unanswered or its option has no such datum.
    /// </summary>
    private static FormPdfTable Table(CanonicalFormField group, FormVersionSchema schema, Dictionary<Guid, JsonElement> answers, string culture,
        FormRecordStoredRow record)
    {
        var questions = schema.Questions.SkipWhile(question => question.FieldId != group.FieldId).Skip(1)
            .TakeWhile(question => question.Repeated == true).ToArray();
        var items = answers.TryGetValue(group.FieldId, out var answer) ? answer.EnumerateArray().ToArray() : [];
        var cells = items.Select((item, position) =>
        {
            var values = item.EnumerateArray().ToDictionary(value => value.GetProperty("fieldId").GetGuid(), value => value.GetProperty("value"));
            var own = record with { References = (record.References ?? []).Where(reference => reference.Row == position).ToArray() };
            return questions.Select(question => values.TryGetValue(question.FieldId, out var value)
                ? (Text: Value(question, value, culture, own), Data: CatalogData(question, value, culture, own)) : (Text: "", Data: [])).ToArray();
        }).ToArray();
        var data = questions.Select((_, column) => cells.SelectMany(row => row[column].Data).DistinctBy(datum => datum.Id).ToArray()).ToArray();
        var headers = questions.SelectMany((question, column) =>
            data[column].Select(datum => question.Label[culture] + " · " + datum.Name).Prepend(question.Label[culture])).ToArray();
        var numeric = questions.SelectMany((question, column) => data[column].Select(datum => datum.Numeric).Prepend(question.Type == "decimal")).ToArray();
        var rows = cells.Select(row => (IReadOnlyList<string>)row.SelectMany((cell, column) => data[column]
            .Select(datum => cell.Data.FirstOrDefault(match => match.Id == datum.Id)?.Value ?? "").Prepend(cell.Text)).ToArray()).ToArray();
        return new(group.Label[culture], headers, numeric, rows);
    }

    /// <summary>
    /// The lines of an answered question: its value and, for a catalog question, one per sealed datum of the chosen options, named
    /// «Pregunta · Dato» (R4): a datum never goes under the value.
    /// </summary>
    private static IReadOnlyList<(string Label, string Value)> Fields(CanonicalFormField question, JsonElement answer, string culture, FormRecordStoredRow record)
    {
        var label = question.Label[culture];
        return [(label, Value(question, answer, culture, record)), .. CatalogData(question, answer, culture, record).Select(datum => (label + " · " + datum.Name, datum.Value))];
    }

    /// <summary>
    /// The sealed data (role data) of the options a catalog question chose, localized, each once with the values of the options that
    /// have it, by comma in the order of the options; a question without a catalog has none.
    /// </summary>
    private static CatalogDatum[] CatalogData(CanonicalFormField question, JsonElement answer, string culture, FormRecordStoredRow record)
    {
        if (question.Source?.Catalog is null || question.Type is not ("choice" or "multiChoice")) return [];
        var locale = DisplayNumbers.Culture(culture);
        var chosen = question.Type == "choice" ? [answer.GetGuid()] : answer.EnumerateArray().Select(value => value.GetGuid()).ToArray();
        return chosen.SelectMany(item => Captured((record.References ?? []).Single(reference => reference.FieldId == question.FieldId && reference.ItemId == item)))
            .Where(field => field.Role == "data").GroupBy(field => field.Id)
            .Select(fields => new CatalogDatum(fields.Key, FieldText(fields.First().Name, locale), string.Join(", ", fields.Select(field => CapturedFieldValue(field, locale))),
                fields.First().Type is "integer" or "decimal")).ToArray();
    }

    // A datum of the chosen options: its own line of the copy or its own column of the block (R4).
    private sealed record CatalogDatum(Guid Id, string Name, string Value, bool Numeric);

    // A datum of a result (RE1-A), written like an answer of its kind.
    private static string ResultValue(FormPdfResultValue value, string culture)
    {
        return value.Value is not { } raw ? FormPdfTexts.Get("NoAnswer", culture) : value.Kind switch
        {
            "number" => DisplayNumbers.Number(decimal.Parse(raw, CultureInfo.InvariantCulture), culture),
            "amount" => DisplayNumbers.Number(decimal.Parse(raw, CultureInfo.InvariantCulture), culture, 2, 2),
            "date" => FormPdfDates.Day(DateOnly.ParseExact(raw, "yyyy-MM-dd", CultureInfo.InvariantCulture), culture),
            _ => raw,
        };
    }

    private static string Value(CanonicalFormField question, JsonElement answer, string culture, FormRecordStoredRow record)
    {
        var locale = DisplayNumbers.Culture(culture);
        return question.Type switch
        {
            "shortText" or "longText" => answer.GetString() ?? FormPdfTexts.Get("NoAnswer", culture),
            "decimal" => DisplayNumbers.Number(answer.GetDecimal(), culture),
            "date" => FormPdfDates.Day(DateOnly.ParseExact(answer.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture), culture),
            "boolean" => FormPdfTexts.Get(answer.GetBoolean() ? "Yes" : "No", culture),
            "multiChoice" => MultipleValue(question, answer, culture, record),
            "choice" when question.Source?.Catalog is not null => CatalogValue((record.References ?? []).Single(reference => reference.FieldId == question.FieldId && reference.ItemId == answer.GetGuid()), locale),
            "choice" => question.Options!.Single(option => option.ChoiceId == answer.GetGuid()).Label[culture],
            _ => throw new InvalidOperationException("The PDF contains an unsupported response value."),
        };
    }
    private static string CatalogValue(FormRecordReferenceRow reference, CultureInfo locale)
    {
        var value = reference.Value is null ? null : reference.ValueType switch
        {
            "Integer" => DisplayNumbers.Number(long.Parse(reference.Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture), locale.Name),
            "Decimal" => DisplayNumbers.Number(decimal.Parse(reference.Value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                CultureInfo.InvariantCulture), locale.Name, minimumDecimals: 2),
            "Date" => FormPdfDates.Day(DateOnly.ParseExact(reference.Value, "yyyy-MM-dd", CultureInfo.InvariantCulture), locale.TwoLetterISOLanguageName),
            _ => throw new InvalidOperationException("The captured catalog value type is invalid."),
        };
        return reference.Text + (value is null ? "" : " · " + value);
    }

    private static FormCatalogCapturedField[] Captured(FormRecordReferenceRow reference) => reference.FieldValuesJson is null ? []
        : JsonSerializer.Deserialize<FormCatalogCapturedField[]>(reference.FieldValuesJson, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("The captured catalog fields are invalid.");

    private static string MultipleValue(CanonicalFormField question, JsonElement answer, string culture, FormRecordStoredRow record)
    {
        if (answer.GetArrayLength() == 0) return FormPdfTexts.Get("NoAnswer", culture);
        return string.Join(", ", answer.EnumerateArray().Select(value => Value(question with { Type = "choice" }, value, culture, record)));
    }

    private static string CapturedFieldValue(FormCatalogCapturedField field, CultureInfo locale) => field.Type switch
    {
        "text" => field.Value.GetString()!,
        "integer" => DisplayNumbers.Number(field.Value.GetInt64(), locale.Name),
        "decimal" => DisplayNumbers.Number(decimal.Parse(field.Value.GetString()!, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
            CultureInfo.InvariantCulture), locale.Name, minimumDecimals: 2),
        "date" => FormPdfDates.Day(DateOnly.ParseExact(field.Value.GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture), locale.TwoLetterISOLanguageName),
        "boolean" => FormPdfTexts.Get(field.Value.GetBoolean() ? "Yes" : "No", locale.TwoLetterISOLanguageName),
        "catalog" => FieldText(field.Text!, locale),
        _ => throw new InvalidOperationException("The captured catalog field type is invalid."),
    };

    private static string FieldText(IReadOnlyDictionary<string, string> texts, CultureInfo locale) =>
        texts.TryGetValue(locale.TwoLetterISOLanguageName, out var value) && !string.IsNullOrWhiteSpace(value) ? value
            : texts.TryGetValue("es", out value) && !string.IsNullOrWhiteSpace(value) ? value
                : texts["en"];

    private sealed class DocumentLayout : IDisposable
    {
        private const float Width = 595.276f;
        private const float Height = 841.89f;
        private const float Margin = 42;
        private const float RightX = 224;
        private const float Bottom = Height - 58;
        private const float LineHeight = 15;
        private const float PhotoWidth = 86;
        private const float PhotoHeight = 72;
        private readonly FormPdfActionSnapshotResponse snapshot;
        private readonly FormResponseStoredRow response;
        private readonly string culture;
        private readonly bool preview;
        private readonly CancellationToken cancellationToken;
        private readonly PdfTextLayout body;
        private readonly PdfTextLayout small;
        private readonly PdfTextLayout heading;
        private readonly PdfTextLayout title;

        private readonly SKPaint ink = new()
        {
            Color = SKColor.Parse("#203227"),
            IsAntialias = true
        };

        private readonly SKPaint muted = new()
        {
            Color = SKColor.Parse("#526258"),
            IsAntialias = true
        };

        private readonly SKPaint line = new()
        {
            Color = SKColor.Parse("#DFE8D9"),
            StrokeWidth = 0.7f,
            IsAntialias = true
        };

        private readonly SKPaint accent = new()
        {
            Color = SKColor.Parse("#285A3D"),
            StrokeWidth = 1.4f,
            IsAntialias = true
        };

        private readonly SKPaint sample = new()
        {
            Color = SKColor.Parse("#F4F6F0"),
            IsAntialias = true
        };
        private readonly List<SKPicture> pages = [];
        private SKPictureRecorder? recorder;
        private SKCanvas canvas = null!;
        private float y;
        private float pageTop;
        private float photoTop;
        private bool photosOpen;

        public DocumentLayout(FormPdfRenderRequest request, string culture, bool preview, SKTypeface regular, SKTypeface bold, SKTypeface emoji, CancellationToken cancellationToken)
        {
            snapshot = request.Snapshot;
            response = request.Response;
            this.culture = culture;
            this.preview = preview;
            this.cancellationToken = cancellationToken;
            body = new(regular, emoji, 10);
            small = new(regular, emoji, 8);
            heading = new(bold, emoji, 11);
            title = new(bold, emoji, 18);
            StartPage();
        }

        private void StartPage()
        {
            recorder = new();
            canvas = recorder.BeginRecording(SKRect.Create(Width, Height));
            canvas.Clear(SKColors.White);
            y = Margin;
            var app = heading.Wrap(snapshot.AppName, 265);
            var design = small.Wrap(snapshot.Design.Name[culture], Width - Margin * 2 - 280);
            for (var index = 0; index < Math.Max(app.Count, design.Count); index++)
            {
                if (index < app.Count) heading.DrawText(canvas, app[index], Margin, y + 11, ink);
                if (index < design.Count) small.DrawText(canvas, design[index], Margin + 280, y + 11, muted);
                y += 15;
            }
            canvas.DrawLine(Margin, y + 5, Width - Margin, y + 5, accent);
            y += 30;
            var record = response.Record;
            var number = record.Prefix + "-" + record.Number.ToString("D6", CultureInfo.InvariantCulture);
            title.DrawText(canvas, number, Margin, y, ink);
            y += 20;
            var name = JsonSerializer.Deserialize<Dictionary<string, string>>(record.NameJson)![culture];
            foreach (var text in body.Wrap(name, Width - Margin * 2))
            {
                body.DrawText(canvas, text, Margin, y, ink);
                y += 14;
            }
            var author = response.Actor.DisplayName ?? FormPdfTexts.Get("UnknownActor", culture);
            var received = FormPdfTexts.Format("Received", culture, Date(response.SubmittedAtUtc), author, ZoneName);
            foreach (var text in small.Wrap(received, Width - Margin * 2))
            {
                small.DrawText(canvas, text, Margin, y, muted);
                y += 12;
            }
            if (preview)
            {
                small.DrawText(canvas, FormPdfTexts.Get("Preview", culture), Margin, y, muted);
                y += 13;
            }
            y += 12;
            pageTop = y;
        }

        private bool Ensure(float height)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (y + height <= Bottom) return false;
            EndPage();
            StartPage();
            return true;
        }

        private void EndPage()
        {
            var current = recorder ?? throw new InvalidOperationException("The PDF page is not open.");
            pages.Add(current.EndRecording());
            current.Dispose();
            recorder = null;
        }

        public void WriteField(string label, string value, (string Text, string Url)? link = null)
        {
            Ensure(24);
            canvas.DrawLine(Margin, y - 5, Width - Margin, y - 5, line);
            var labels = body.Wrap(label, RightX - Margin - 18);
            var values = body.Wrap(value, Width - Margin - RightX);
            for (var index = 0; index < Math.Max(labels.Count, values.Count); index++)
            {
                var continued = Ensure(LineHeight);
                if (continued && index >= labels.Count) small.DrawText(canvas, FormPdfTexts.Get("Continued", culture), Margin, y + 10, muted);
                if (index < labels.Count) body.DrawText(canvas, labels[index], Margin, y + 10, muted);
                if (index < values.Count) body.DrawText(canvas, values[index], RightX, y + 10, ink);
                y += LineHeight;
            }
            // A link goes under the value, in the color of the headings, with its area clickable in the PDF.
            if (link is { } target)
            {
                Ensure(LineHeight);
                body.DrawText(canvas, target.Text, RightX, y + 10, accent);
                using var url = canvas.DrawUrlAnnotation(new SKRect(RightX, y, RightX + body.MeasureText(target.Text), y + LineHeight), target.Url);
                y += LineHeight;
            }
            y += 10;
        }

        /// <summary>
        /// The block as a table under its name: the number of the item and a column per question, with a line between columns,
        /// numbers to the right and text wrapped in its cell. An item that does not fit goes on the next page under the header again.
        /// </summary>
        public void WriteTable(FormPdfTable table)
        {
            const float numberWidth = 28;
            const float padding = 4;
            const float headerLine = 11;
            float[] widths = [numberWidth, .. table.Headers.Select(_ => (Width - Margin * 2 - numberWidth) / table.Headers.Count)];
            var lefts = widths.Select((_, column) => Margin + widths.Take(column).Sum()).ToArray();
            bool[] numeric = [true, .. table.Numeric];
            string[] names = ["", .. table.Headers];
            var headers = names.Select((text, column) => small.Wrap(text, widths[column] - padding * 2)).ToArray();
            var headerHeight = 6 + headers.Max(lines => lines.Count) * headerLine;
            var rows = table.Rows.Select((row, index) => ((string[])[(index + 1).ToString(CultureInfo.InvariantCulture), .. row])
                .Select((text, column) => body.Wrap(text, widths[column] - padding * 2)).ToArray()).ToArray();
            var titles = body.Wrap(table.Title, Width - Margin * 2);
            // The name, the header and the first item go together; an item longer than a page, with as much of it as fits.
            var above = titles.Count * LineHeight + 6 + headerHeight;
            Ensure(above + Math.Min(6 + rows[0].Max(lines => lines.Count) * LineHeight, Bottom - pageTop - above));
            canvas.DrawLine(Margin, y - 5, Width - Margin, y - 5, line);
            foreach (var part in titles)
            {
                body.DrawText(canvas, part, Margin, y + 10, muted);
                y += LineHeight;
            }
            y += 6;
            var top = y;
            Header();
            foreach (var cells in rows)
            {
                var count = cells.Max(lines => lines.Count);
                var height = 6 + count * LineHeight;
                // A whole item moves to the next page; one longer than a page goes on there line by line.
                if (y + height > Bottom && height <= Bottom - pageTop - headerHeight) Break();
                for (var index = 0; index < count; index++)
                {
                    if (y + LineHeight + 6 > Bottom) Break();
                    for (var column = 0; column < cells.Length; column++)
                        if (index < cells[column].Count) Draw(body, cells[column][index], column, y + 13, ink);
                    y += LineHeight;
                }
                y += 6;
                canvas.DrawLine(Margin, y, Width - Margin, y, line);
            }
            Columns(top, y);
            y += 16;

            void Header()
            {
                canvas.DrawLine(Margin, y, Width - Margin, y, line);
                for (var column = 0; column < headers.Length; column++)
                    for (var index = 0; index < headers[column].Count; index++)
                        Draw(small, headers[column][index], column, y + 9 + index * headerLine, muted);
                y += headerHeight;
                canvas.DrawLine(Margin, y, Width - Margin, y, line);
            }
            void Break()
            {
                Columns(top, y);
                EndPage();
                StartPage();
                top = y;
                Header();
            }
            void Columns(float from, float to)
            {
                for (var column = 1; column < lefts.Length; column++) canvas.DrawLine(lefts[column], from, lefts[column], to, line);
            }
            void Draw(PdfTextLayout font, string text, int column, float baseline, SKPaint paint)
            {
                var x = numeric[column] ? lefts[column] + widths[column] - padding - font.MeasureText(text.TrimEnd()) : lefts[column] + padding;
                font.DrawText(canvas, numeric[column] ? text.TrimEnd() : text, x, baseline, paint);
            }
        }

        public void WritePhoto(SKImage? image, int index, int count)
        {
            const int columns = 3;
            if (index % columns == 0)
            {
                Ensure(PhotoHeight + 15);
                photoTop = y;
                photosOpen = true;
            }
            var x = RightX + (index % columns) * (PhotoWidth + 10);
            if (image is null)
            {
                canvas.DrawRect(x, photoTop, PhotoWidth, PhotoHeight, sample);
                canvas.DrawLine(x + 8, photoTop + PhotoHeight - 12, x + 32, photoTop + 18, line);
                canvas.DrawLine(x + 32, photoTop + 18, x + PhotoWidth - 8, photoTop + PhotoHeight - 12, line);
                var words = small.Wrap(FormPdfTexts.Get("ExamplePhoto", culture), PhotoWidth - 10);
                for (var part = 0; part < words.Count; part++) small.DrawText(canvas, words[part], x + 5, photoTop + PhotoHeight + 10 + part * 10, muted);
            }
            else
            {
                var ratio = Math.Min(PhotoWidth / image.Width, PhotoHeight / image.Height);
                var width = image.Width * ratio;
                var height = image.Height * ratio;
                canvas.DrawImage(image, new SKRect(x, photoTop, x + width, photoTop + height), new SKSamplingOptions(SKFilterMode.Linear), ink);
            }
            if (index % columns == columns - 1 || index == count - 1) y = photoTop + PhotoHeight + 24;
        }

        public void EndPhotos()
        {
            if (photosOpen)
            {
                y = Math.Max(y, photoTop + PhotoHeight + 24);
                photosOpen = false;
            }
        }

        /// <summary>Room between a zone of results and what follows (RE1-A).</summary>
        public void Space(float points) => y += points;

        /// <summary>The name of a zone above its fields, in the small muted style of the approval's label (RE1-A).</summary>
        public void WriteSection(string title)
        {
            y += 6;
            Ensure(48);
            foreach (var part in small.Wrap(title, Width - Margin * 2))
            {
                small.DrawText(canvas, part, Margin, y + 10, muted);
                y += 14;
            }
            y += 8;
        }

        public void WriteApproval()
        {
            if (!snapshot.Design.IncludeApproval) return;
            y += 14;
            Ensure(50);
            canvas.DrawLine(Margin, y - 5, Width - Margin, y - 5, line);
            small.DrawText(canvas, FormPdfTexts.Get("ApprovalLabel", culture), Margin, y + 10, muted);
            y += 23;
            var text = preview ? FormPdfTexts.Get("ApprovalPlaceholder", culture) : FormPdfTexts.Format("Approval", culture,
                snapshot.Decision!.ActorName ?? FormPdfTexts.Get("UnknownActor", culture), Date(snapshot.Decision.DecidedAtUtc), ZoneName);
            foreach (var part in body.Wrap(text, Width - Margin * 2))
            {
                Ensure(LineHeight);
                body.DrawText(canvas, part, Margin, y, ink);
                y += LineHeight;
            }
            y += 8;
        }

        public void WriteFooter(string text)
        {
            y += 18;
            foreach (var part in small.Wrap(text, Width - Margin * 2))
            {
                Ensure(12);
                small.DrawText(canvas, part, Margin, y, muted);
                y += 12;
            }
        }
        // The hours are in the zone sealed in the snapshot (the account of whoever loaded the response), named next to them; without one, UTC.
        private TimeZoneInfo Zone => snapshot.TimeZoneId is { } id && TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : TimeZoneInfo.Utc;
        private string ZoneName => Zone == TimeZoneInfo.Utc ? "UTC" : snapshot.TimeZoneId!;
        private string Date(DateTime value) => FormPdfDates.Moment(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(value, DateTimeKind.Utc), Zone), culture);

        public byte[] Finish()
        {
            EndPage();
            using var output = new MemoryStream();
            using var document = SKDocument.CreatePdf(output, new SKDocumentPdfMetadata
            {
                Title = snapshot.Design.Name[culture],
                Creator = snapshot.AppName,
                EncodingQuality = 90
            });
            for (var index = 0; index < pages.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = document.BeginPage(Width, Height);
                page.DrawPicture(pages[index]);
                var version = FormPdfTexts.Format("Version", culture, response.Record.VersionNumber);
                var pageNumber = FormPdfTexts.Format("Page", culture, index + 1, pages.Count);
                small.DrawText(page, version, Margin, Height - 30, muted);
                small.DrawText(page, pageNumber, Width - Margin - small.MeasureText(pageNumber), Height - 30, muted);
                document.EndPage();
            }
            document.Close();
            return output.ToArray();
        }

        public void Dispose()
        {
            foreach (var page in pages) page.Dispose();
            recorder?.Dispose();
            body.Dispose();
            small.Dispose();
            heading.Dispose();
            title.Dispose();
            ink.Dispose();
            muted.Dispose();
            line.Dispose();
            accent.Dispose();
            sample.Dispose();
        }
    }
}
