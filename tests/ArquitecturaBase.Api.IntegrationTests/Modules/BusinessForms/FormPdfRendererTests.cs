using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Infrastructure.Documents.Pdf;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Pdf;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

public sealed class FormPdfRendererTests
{

    [Fact]
    public async Task Mixed_emoji_in_fixed_names_answers_and_footer_have_self_contained_glyph_outlines()
    {
        var fixture = new FormPdfRendererFixture();
        var row = fixture.Snapshot.Response.Record;
        var schema = System.Text.Json.JsonSerializer.Deserialize<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormVersionSchema>(
            row.SchemaJson, System.Text.Json.JsonSerializerOptions.Web)!;
        var notesId = schema.Questions.Single(question => question.Type == "longText").FieldId;
        using var valuesDocument = System.Text.Json.JsonDocument.Parse(row.ValuesJson);
        var values = valuesDocument.RootElement.EnumerateArray().Select(value => new
        {
            fieldId = value.GetProperty("fieldId").GetGuid(),
            value = value.GetProperty("fieldId").GetGuid() == notesId
                ? (object)"Revisá áéíóú ñ 😀 👍🏽 🚧 📸 👩‍💻 🇦🇷 final"
                : value.GetProperty("value").Clone()
        }).ToArray();
        var fixedSnapshot = fixture.Snapshot.Snapshot;
        var request = fixture.Snapshot with
        {
            Snapshot = fixedSnapshot with
            {
                AppName = "Empresa 🚧",
                Design = fixedSnapshot.Design with
                {
                    Name = new Dictionary<string, string> { ["es"] = "Comprobante 📸", ["en"] = "Receipt 📸" },
                    Footer = new Dictionary<string, string> { ["es"] = "Fin 👍🏽", ["en"] = "End 👍🏽" }
                },
                Decision = fixedSnapshot.Decision! with { ActorName = "Ana 🇦🇷" }
            },
            Response = fixture.Snapshot.Response with
            {
                Actor = fixture.Snapshot.Response.Actor with { DisplayName = "Juan 👩‍💻" },
                Record = row with
                {
                    NameJson = "{\"es\":\"Visita 😀\",\"en\":\"Visit 😀\"}",
                    SchemaJson = System.Text.Json.JsonSerializer.Serialize(schema with
                    {
                        Questions = schema.Questions.Select(question => question.FieldId == notesId
                            ? question with { Label = new Dictionary<string, string> { ["es"] = "Observaciones 🚧", ["en"] = "Notes 🚧" } }
                            : question).ToArray()
                    }, System.Text.Json.JsonSerializerOptions.Web),
                    ValuesJson = System.Text.Json.JsonSerializer.Serialize(values)
                }
            }
        };

        var bytes = await fixture.Renderer.RenderAsync(request, "es", false, TestContext.Current.CancellationToken);

        await fixture.ExportAsync(bytes, "emoji-mixed-es");
        var structure = Encoding.Latin1.GetString(bytes);
        Assert.Contains("/Subtype /Type3", structure, StringComparison.Ordinal);
        Assert.Contains("/CharProcs", structure, StringComparison.Ordinal);
        var outlines = Regex.Matches(structure, @"/CharProcs <<(.*?)>>", RegexOptions.Singleline)
            .Cast<Match>().SelectMany(dictionary => Regex.Matches(dictionary.Groups[1].Value, @"/g([0-9A-F]+)\s+\d+ 0 R").Cast<Match>())
            .Select(glyph => glyph.Groups[1].Value).Where(glyph => glyph != "0").Distinct(StringComparer.Ordinal);
        Assert.Equal(6, outlines.Count());
    }

    [Fact]
    public async Task A_preview_with_an_untranslated_form_name_uses_the_original_with_the_real_renderer_and_no_private_reads()
    {
        var fixture = new FormPdfRendererFixture();
        var row = fixture.Snapshot.Response.Record;
        var schema = System.Text.Json.JsonSerializer.Deserialize<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormVersionSchema>(
            row.SchemaJson, System.Text.Json.JsonSerializerOptions.Web)!;
        var definition = new ArquitecturaBase.Application.Modules.BusinessForms.Models.FormRuleDefinitionRow(
            row.DefinitionId, "{\"es\":\"Visita original\"}", "es",
            ArquitecturaBase.Application.Modules.BusinessForms.Services.FormDraftPolicy.Serialize(
                new ArquitecturaBase.Application.Modules.BusinessForms.Models.FormQuestionSchema(1, schema.Questions)), []);
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider(new DateTimeOffset(2026, 10, 17, 12, 0, 0, TimeSpan.Zero));
        var issuer = new ArquitecturaBase.Application.Modules.BusinessForms.Services.FormPdfPreviewIssuer(fixture.Renderer, fixture, clock);

        var result = await issuer.IssueAsync(definition, fixture.Snapshot.Snapshot.Design, "en", TestContext.Current.CancellationToken);

        await using var content = result.Content;
        using var output = new MemoryStream();
        await content.CopyToAsync(output, TestContext.Current.CancellationToken);
        Assert.Equal("es", result.Culture);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(output.ToArray(), 0, 5));
        Assert.Empty(fixture.OpenedKeys);
        Assert.Equal(0, fixture.ReferenceReads);
        await fixture.ExportAsync(output.ToArray(), "preview-name-fallback-es");
    }

    [Fact]
    public void Wrapping_preserves_every_grapheme_in_long_words_and_respects_the_available_width()
    {
        using var face = PdfFonts.Load(false);
        using var emoji = PdfFonts.LoadEmoji();
        using var layout = new PdfTextLayout(face, emoji, 10);
        var text = "Revisá áéíóú ñ " + new string('W', 300) + " e\u0301 😀 final";
        var lines = layout.Wrap(text, 110);
        Assert.True(lines.Count > 3);
        Assert.Equal(text, string.Concat(lines));
        Assert.All(lines, line => Assert.InRange(layout.MeasureText(line), 0, 110.01f));
        Assert.All(lines, line => Assert.False(line.Length > 0 && char.IsLowSurrogate(line[0])));
    }

    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    public async Task A_receipt_embeds_fonts_and_preserves_color_while_reading_only_photo_thumbnails(string culture)
    {
        var fixture = new FormPdfRendererFixture();
        var bytes = await fixture.Renderer.RenderAsync(fixture.Snapshot, culture, false, TestContext.Current.CancellationToken);
        var structure = Encoding.Latin1.GetString(bytes);
        Assert.Contains("/FontFile2", structure, StringComparison.Ordinal);
        Assert.True(Regex.Count(structure, @"/Type\s*/Page\b") == 1);
        Assert.Contains("/Subtype /Image", structure, StringComparison.Ordinal);
        var imageOffset = structure.IndexOf("/Subtype /Image", StringComparison.Ordinal);
        var contentOffset = structure.IndexOf("stream\n", imageOffset, StringComparison.Ordinal) + 7;
        var contentEnd = structure.IndexOf("\nendstream", contentOffset, StringComparison.Ordinal);
        using var photo = Assert.IsType<SkiaSharp.SKBitmap>(SkiaSharp.SKBitmap.Decode(bytes[contentOffset..contentEnd]));
        var background = photo.GetPixel(10, 10);
        Assert.True(background.Green > background.Red + 5, "The embedded photo must retain its green background.");
        Assert.Equal(new[] { fixture.ThumbnailKey }, fixture.OpenedKeys);
        Assert.Equal(1, fixture.ReferenceReads);
        await fixture.ExportAsync(bytes, "receipt-" + culture);
    }

    [Fact]
    public async Task Disabling_photos_keeps_the_file_metadata_and_never_opens_private_content()
    {
        var fixture = new FormPdfRendererFixture();
        var snapshot = fixture.Snapshot with
        {
            Snapshot = fixture.Snapshot.Snapshot with
            {
                Design = fixture.Snapshot.Snapshot.Design with { IncludePhotos = false }
            }
        };
        var bytes = await fixture.Renderer.RenderAsync(snapshot, "es", false, TestContext.Current.CancellationToken);
        Assert.DoesNotContain("/Subtype /Image", Encoding.Latin1.GetString(bytes), StringComparison.Ordinal);
        Assert.Empty(fixture.OpenedKeys);
        Assert.Equal(0, fixture.ReferenceReads);
        await fixture.ExportAsync(bytes, "photos-off-es");
    }

    [Theory]
    [InlineData("es", "12,5", "Litros")]
    [InlineData("en", "12.5", "Liters")]
    public void The_block_reads_its_items_in_a_table_with_a_column_per_question_of_its_version(string culture, string quantity, string unit)
    {
        var table = Table(new FormPdfRendererFixture().BlockSnapshot(), culture);

        Assert.Equal(culture == "es" ? "Artículos" : "Items", table.Title);
        Assert.Equal(culture == "es" ? ["Cantidad recibida", "Unidad", "Observación"] : ["Quantity received", "Unit", "Note"], table.Headers);
        Assert.Equal([true, false, false], table.Numeric);
        Assert.Equal(2, table.Rows.Count);
        Assert.Equal([quantity, unit], table.Rows[0].Take(2));
        Assert.StartsWith("Llegó con el envase golpeado", table.Rows[0][2], StringComparison.Ordinal);
        // The second item left its note empty.
        Assert.Equal(["25", unit, ""], table.Rows[1]);
    }

    [Fact]
    public async Task A_block_in_the_design_draws_its_table_and_its_questions_never_go_apart()
    {
        var fixture = new FormPdfRendererFixture();
        var plain = await fixture.Renderer.RenderAsync(fixture.Snapshot, "es", false, TestContext.Current.CancellationToken);

        var bytes = await fixture.Renderer.RenderAsync(fixture.BlockSnapshot(), "es", false, TestContext.Current.CancellationToken);
        var apart = await fixture.Renderer.RenderAsync(fixture.BlockSnapshot(blockInDesign: false), "es", false, TestContext.Current.CancellationToken);

        Assert.True(bytes.Length > plain.Length);
        Assert.Equal(plain.Length, apart.Length);
        Assert.Equal(1, Regex.Count(Encoding.Latin1.GetString(bytes), @"/Type\s*/Page\b"));
        await fixture.ExportAsync(bytes, "block-es");
    }

    [Fact]
    public async Task The_results_of_external_actions_go_above_the_answers()
    {
        var fixture = new FormPdfRendererFixture();
        var plain = await fixture.Renderer.RenderAsync(fixture.Snapshot, "es", false, TestContext.Current.CancellationToken);
        var request = fixture.Snapshot with
        {
            Results = [new("Emitir comprobante en ARCA", [new("Comprobante", "text", "Factura C 0004-00000012"),
                new("Código de autorización", "text", "74512345678901"), new("Vencimiento del código", "date", "2026-11-19")])],
        };

        var bytes = await fixture.Renderer.RenderAsync(request, "es", false, TestContext.Current.CancellationToken);

        Assert.True(bytes.Length > plain.Length);
        await fixture.ExportAsync(bytes, "result-es");
    }

    [Fact]
    public async Task A_long_block_continues_on_the_next_page()
    {
        var fixture = new FormPdfRendererFixture();

        var bytes = await fixture.Renderer.RenderAsync(fixture.BlockSnapshot(items: 60), "en", false, TestContext.Current.CancellationToken);

        Assert.Equal(3, Regex.Count(Encoding.Latin1.GetString(bytes), @"/Type\s*/Page\b"));
        await fixture.ExportAsync(bytes, "block-long-en");
    }

    [Fact]
    public async Task A_block_without_items_has_no_rows_and_still_has_its_line_in_the_copy()
    {
        var fixture = new FormPdfRendererFixture();
        var request = fixture.BlockSnapshot(items: 0);
        var plain = await fixture.Renderer.RenderAsync(fixture.Snapshot, "es", false, TestContext.Current.CancellationToken);

        var bytes = await fixture.Renderer.RenderAsync(request, "es", false, TestContext.Current.CancellationToken);

        Assert.Empty(Table(request, "es").Rows);
        // «Artículos · Sin respuesta» is one more line of the copy.
        Assert.True(bytes.Length > plain.Length);
        await fixture.ExportAsync(bytes, "block-empty-es");
    }

    // R4 («nada debajo de otro dato»): a datum of a catalog question of the block is one more column, «Pregunta · Dato», right after
    // its question; empty where the option of the item does not have it, and a number to the right.
    [Fact]
    public async Task A_catalog_question_of_the_block_puts_each_datum_in_a_column_right_after_it()
    {
        var fixture = new FormPdfRendererFixture(); var original = fixture.Snapshot.Response.Record;
        var catalog = Guid.NewGuid(); var alcohol = Guid.NewGuid(); var bleach = Guid.NewGuid();
        static Dictionary<string, string> Text(string es, string en) => new() { ["es"] = es, ["en"] = en };
        var group = new CanonicalFormField(Guid.NewGuid(), "items", "group", Text("Artículos", "Items"), null, false, null, null, Rows: new(0, 99));
        var product = new CanonicalFormField(Guid.NewGuid(), "product", "choice", Text("Artículo", "Item"), null, true, null, null, Source: new(catalog), Repeated: true);
        var quantity = new CanonicalFormField(Guid.NewGuid(), "quantity", "decimal", Text("Cantidad", "Quantity"), null, true, null, null, Repeated: true);
        var category = new FormCatalogCapturedField(Guid.NewGuid(), "category", Text("Rubro", "Category"), "text", "data", JsonSerializer.SerializeToElement("Limpieza"));
        var kind = new FormCatalogCapturedField(Guid.NewGuid(), "kind", Text("Tipo", "Kind"), "text", "data", JsonSerializer.SerializeToElement("Consumibles"));
        var content = new FormCatalogCapturedField(Guid.NewGuid(), "content", Text("Contenido", "Content"), "decimal", "data", JsonSerializer.SerializeToElement("1.5"));
        var use = new FormCatalogCapturedField(Guid.NewGuid(), "use", Text("Uso", "Use"), "text", "filter", JsonSerializer.SerializeToElement("Hogar"));
        static string Captured(params FormCatalogCapturedField[] fields) => JsonSerializer.Serialize(fields, JsonSerializerOptions.Web);
        var record = original with
        {
            SchemaJson = FormDraftPolicy.Serialize(new FormVersionSchema(1, [group, product, quantity])),
            ValuesJson = JsonSerializer.Serialize(new[] { new { fieldId = group.FieldId, value = new[]
            {
                new object[] { new { fieldId = product.FieldId, value = alcohol }, new { fieldId = quantity.FieldId, value = 2m } },
                new object[] { new { fieldId = product.FieldId, value = bleach }, new { fieldId = quantity.FieldId, value = 3m } },
            } } }),
            Files = [],
            References =
            [
                new(original.RecordId, product.FieldId, catalog, 1, alcohol, "Alcohol 70%", null, "Artículos", FieldValuesJson: Captured(category, kind, content, use)),
                new(original.RecordId, product.FieldId, catalog, 1, bleach, "Lavandina", null, "Artículos", FieldValuesJson: Captured(category), Row: 1),
            ],
        };
        var request = fixture.Snapshot with
        {
            Response = fixture.Snapshot.Response with { Record = record },
            Snapshot = fixture.Snapshot.Snapshot with { Design = fixture.Snapshot.Snapshot.Design with { QuestionIds = [group.FieldId], IncludePhotos = false } },
        };

        var table = Table(request, "es");

        Assert.Equal(["Artículo", "Artículo · Rubro", "Artículo · Tipo", "Artículo · Contenido", "Cantidad"], table.Headers);
        Assert.Equal([false, false, false, true, true], table.Numeric);
        Assert.Equal(["Alcohol 70%", "Limpieza", "Consumibles", "1,50", "2"], table.Rows[0]);
        Assert.Equal(["Lavandina", "Limpieza", "", "", "3"], table.Rows[1]);
        var bytes = await fixture.Renderer.RenderAsync(request, "es", false, TestContext.Current.CancellationToken);
        Assert.Equal(1, Regex.Count(Encoding.Latin1.GetString(bytes), @"/Type\s*/Page\b"));
        await fixture.ExportAsync(bytes, "block-catalog-es");
    }

    private static FormPdfTable Table(ArquitecturaBase.Application.Modules.BusinessForms.Models.FormPdfRenderRequest request, string culture)
    {
        var record = request.Response.Record;
        var schema = System.Text.Json.JsonSerializer.Deserialize<ArquitecturaBase.Application.Modules.BusinessForms.Models.FormVersionSchema>(
            record.SchemaJson, System.Text.Json.JsonSerializerOptions.Web)!;
        using var document = System.Text.Json.JsonDocument.Parse(record.ValuesJson);
        var answers = document.RootElement.EnumerateArray().ToDictionary(value => value.GetProperty("fieldId").GetGuid(), value => value.GetProperty("value").Clone());
        var method = typeof(SkiaFormPdfRenderer).GetMethod("Table", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.NotNull(method);
        return Assert.IsType<FormPdfTable>(method.Invoke(null, [schema.Questions.Single(question => question.Type == "group"), schema, answers, culture, record]));
    }

    [Fact]
    public async Task Long_responses_flow_to_multiple_A4_pages()
    {
        var fixture = new FormPdfRendererFixture();
        var bytes = await fixture.Renderer.RenderAsync(fixture.LongSnapshot(), "es", false, TestContext.Current.CancellationToken);
        var structure = Encoding.Latin1.GetString(bytes);
        Assert.True(Regex.Count(structure, @"/Type\s*/Page\b") >= 3);
        await fixture.ExportAsync(bytes, "long-es");
    }

    [Fact]
    public async Task Preview_does_not_read_real_files_and_issued_receipts_require_an_approval()
    {
        var fixture = new FormPdfRendererFixture();
        var pending = fixture.Snapshot with
        {
            Snapshot = fixture.Snapshot.Snapshot with { Decision = null }
        };
        await fixture.Renderer.RenderAsync(pending, "es", true, TestContext.Current.CancellationToken);
        Assert.Empty(fixture.OpenedKeys);
        Assert.Equal(0, fixture.ReferenceReads);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Renderer.RenderAsync(pending, "es", false, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Explicit_paragraph_breaks_keep_the_blank_line_between_answers()
    {
        using var face = PdfFonts.Load(false);
        using var emoji = PdfFonts.LoadEmoji();
        using var layout = new PdfTextLayout(face, emoji, 10);
        Assert.Equal(new[] { "Primera", "", "Última" }, layout.Wrap("Primera\r\n\r\nÚltima", 200));
    }

    [Fact]
    public async Task A_photo_from_another_response_is_rejected_before_opening_private_storage()
    {
        var fixture = new FormPdfRendererFixture();
        var record = fixture.Snapshot.Response.Record with { RecordId = Guid.NewGuid() };
        var snapshot = fixture.Snapshot with
        {
            Response = fixture.Snapshot.Response with { Record = record }
        };
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fixture.Renderer.RenderAsync(snapshot, "es", false, TestContext.Current.CancellationToken));
        Assert.Empty(fixture.OpenedKeys);
    }
}
