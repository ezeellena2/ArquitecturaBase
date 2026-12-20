using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Caching;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Caching;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

/// <summary>
/// AB-359: el resumen del detalle de un catálogo (las cuentas por campo y el chequeo de presentación, sobre todas sus opciones
/// activas) lo calcula PostgreSQL sin expresiones regulares y da lo mismo que <see cref="FormCatalogFieldPresentation.Check"/>, también
/// con un texto que sólo tiene blancos de Unicode, un emoji en el borde de los 30 y una parte en blanco. Se lee una vez por estado: la
/// otra copia de la Api lo toma de Redis hasta el próximo guardado, y con Redis sin responder sale de la base.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class FormCatalogDetailSummaryQueryTests(ApiFactory factory)
{
    private static readonly string[] Cultures = ["es", "en"];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_sql_summary_shows_what_the_dotnet_check_does_with_unicode_blanks_and_emoji()
    {
        var seeded = await SeedAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var reader = scope.ServiceProvider.GetRequiredService<IFormCatalogReader>();

        foreach (var presentation in new[] { null, seeded.Presentation })
        {
            var summary = await reader.FindDetailSummaryAsync(seeded.CatalogId,
                FormCatalogFieldPresentation.SummaryRequest("Text", seeded.Fields, presentation, Cultures, includeFieldCounts: true), Ct);
            var expected = FormCatalogFieldPresentation.Check(presentation, seeded.Fields, seeded.Items,
                new Dictionary<Guid, FormCatalogItemLabelRow>(), "Text", Cultures);

            Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(summary.PresentationCheck));
            Assert.All(summary.PresentationCheck.Cultures, culture =>
            {
                // La traducción en blanco cae al original, y eso y el emoji de dos unidades pasan el tope; el que suma 30 no.
                Assert.Equal([seeded.BlankEnglishId, seeded.EmojiId], culture.TitleExamples.Select(example => example.ItemId));
                Assert.Equal(new string('e', 31), culture.TitleExamples[0].Title);
                Assert.Equal(seeded.LongDetailId, Assert.Single(culture.DescriptionExamples).ItemId);
            });
            Assert.Equal(2, summary.FieldValues[seeded.NoteId]);
        }
    }

    [Fact]
    public async Task Another_host_takes_the_summary_of_a_saved_catalog_from_redis_until_the_next_save()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        var connectionString = await scenario.ScopeAsync(services => Task.FromResult(
            services.GetRequiredService<ApplicationDbContext>().Database.GetConnectionString()));
        await using var other = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", connectionString));
        using var first = scenario.Client();
        using var second = other.CreateClient();
        second.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, scenario.ManagerId.ToString("D"));
        var path = $"/api/forms/catalogs/{scenario.CatalogId}";

        using var current = await first.GetAsync(path, Ct);
        var revision = (await current.ReadJsonAsync()).GetProperty("revision").GetInt64();

        // El guardado lee el resumen de su estado después de confirmar; la otra copia lo toma de Redis, y la primera también.
        for (var save = 1; save <= 2; save++)
        {
            using var renamed = await first.PutAsJsonAsync(path, new
            {
                expectedRevision = revision,
                name = new { es = $"Proveedores {save}", en = $"Suppliers {save}" },
                description = new { es = "Proveedores", en = "Suppliers" },
                items = Array.Empty<object>(),
            }, Ct);
            Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
            revision++;

            var detail = await DetailReadingSummariesAsync(second, path, expected: 0);
            Assert.Equal(revision, detail.GetProperty("revision").GetInt64());
            // Las tres opciones tienen su zona, su tipo y su CUIT.
            Assert.All(detail.GetProperty("fields").EnumerateArray(), field => Assert.Equal(3, field.GetProperty("valuesCount").GetInt32()));
            Assert.Equal(revision, (await DetailReadingSummariesAsync(first, path, expected: 0)).GetProperty("revision").GetInt64());
        }
    }

    [Fact]
    public async Task With_redis_not_answering_the_summary_comes_from_postgresql()
    {
        var seeded = await SeedAsync();
        var cache = new RedisCache(
            DroppedSocketRedis.Create(),
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new RedisCacheOptions { KeyPrefix = RedisCacheTests.NewPrefix() }),
            NullLogger<RedisCache>.Instance,
            TimeProvider.System);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var request = FormCatalogFieldPresentation.SummaryRequest("Text", seeded.Fields, seeded.Presentation, Cultures, includeFieldCounts: true);

        var hashing = factory.Services.GetRequiredService<IOptions<LoginCodeHashOptions>>();

        var summary = await new FormCatalogReader(db, cache, hashing, NullLogger<FormCatalogReader>.Instance)
            .FindDetailSummaryAsync(seeded.CatalogId, request, Ct);

        Assert.All(summary.PresentationCheck.Cultures, culture => Assert.Equal(2, culture.TitleTooLongCount));
        Assert.Equal(2, summary.FieldValues[seeded.NoteId]);
    }

    // The detail, after checking how many times reading it ran the summary's SQL.
    private async Task<JsonElement> DetailReadingSummariesAsync(HttpClient client, string path, int expected)
    {
        using var sql = factory.CaptureSqlCommands();
        using var detail = await client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        Assert.Equal(expected, sql.Commands.Count(command => command.CommandText.Contains("field_counts", StringComparison.Ordinal)));
        return await detail.ReadJsonAsync();
    }

    private sealed record Seeded(Guid CatalogId, IReadOnlyList<BusinessFormCatalogField> Fields, FormCatalogPresentation Presentation,
        IReadOnlyList<FormCatalogStoredItemRow> Items, Guid NoteId, Guid BlankEnglishId, Guid EmojiId, Guid LongDetailId);

    // A catalog written in Spanish whose title is the text and a note, and whose description is the detail, with an option in each of
    // the cases where the SQL and .NET could part: a translation blank only in Unicode spaces, an emoji at 31 and at 30 UTF-16 units, a blank note
    // that would add its separator, a detail of 301 units and an inactive option that never counts.
    private async Task<Seeded> SeedAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var name = "Resumen " + Guid.NewGuid().ToString("N")[..10];
        var catalog = BusinessFormCatalog.CreateManual("es", Names(name), Names(name));
        var note = new BusinessFormCatalogField(Guid.CreateVersion7(), "nota", Names("Nota"), "text", null, false, false, null, null, 300,
            "data", 0, true);
        var presentation = new FormCatalogPresentation(["text", note.Id.ToString("D")], ["detail"]);
        Assert.True(catalog.SetFields([note], JsonSerializer.Serialize(presentation, JsonSerializerOptions.Web)).IsSuccess);
        db.Add(catalog);
        var items = new List<BusinessFormCatalogItem>();
        BusinessFormCatalogItem Add(string? textEs, string? textEn, string? detailEs = null, string? noteValue = null, bool active = true)
        {
            var item = catalog.AddManualItem("C" + items.Count, textEs, textEn, detailEs, null, items.Count + 1).Value;
            if (noteValue is not null)
                Assert.True(catalog.SetManualItemFields(item, JsonSerializer.Serialize(new Dictionary<Guid, string> { [note.Id] = noteValue })).IsSuccess);
            if (!active) Assert.True(catalog.SetManualItemActive(item, false).IsSuccess);
            db.Add(item);
            items.Add(item);
            return item;
        }

        var blankEnglish = Add(new string('e', 31), "\u00A0\u3000\u2028\u0085");
        var emoji = Add(new string('a', 29) + "😀", null);
        Add(new string('b', 28) + "😀", null);
        Add(new string('c', 27), null, noteValue: "\u2028 \u205F");
        Add("Con nota", null, noteValue: "x");
        var longDetail = Add("Detalle", null, detailEs: new string('d', 299) + "😀");
        Add(new string('z', 40), null, active: false);
        await db.SaveChangesAsync(Ct);
        return new(catalog.Id, [note], presentation, FormCatalogFieldPresentation.ToRows(items), note.Id, blankEnglish.Id, emoji.Id,
            longDetail.Id);
    }

    private static Dictionary<string, string> Names(string text) => new() { ["es"] = text, ["en"] = text };
}
