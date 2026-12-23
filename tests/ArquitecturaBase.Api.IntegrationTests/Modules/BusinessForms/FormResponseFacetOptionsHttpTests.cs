using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

public sealed partial class FormResponseEndpointsTests
{
    [Fact]
    public async Task Filter_options_keep_historical_labels_and_ownership_without_counting_matching_responses()
    {
        await using var scenario = await FormRecipientScenario.CreateAsync(factory, Ct);
        var version = await scenario.PublishForPreparationAsync(factory, Ct);
        var readerId = await scenario.AddPersonAsync("Response reader", [BusinessFormsPermissions.RecordsRead], Ct);
        using var first = scenario.Client("es", scenario.FirstId);
        using var second = scenario.Client("es", scenario.SecondId);
        using var reader = scenario.Client("en", readerId);
        using var denied = scenario.Client("es", scenario.FormsOnlyId);
        using var anonymous = scenario.Host.CreateClient();

        async Task CaptureAsync(HttpClient actor, Guid item)
        {
            using var body = new MultipartFormDataContent
            {
                { new StringContent(Guid.NewGuid().ToString("D")), "requestId" },
                { new StringContent(version.ToString("D")), "versionId" },
                { new StringContent(JsonSerializer.Serialize(new[] { new { fieldId = scenario.QuestionId, value = item.ToString("D") } })), "answers" },
            };
            using var response = await actor.PostAsync($"/api/forms/entries/{scenario.DefinitionId}", body, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await CaptureAsync(first, scenario.FirstItemId);
        await CaptureAsync(second, scenario.SecondItemId);
        await scenario.ScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var reference = await db.Set<BusinessFormRecordReference>().SingleAsync(value => value.DefinitionId == scenario.DefinitionId
                && value.FieldId == scenario.QuestionId && value.ItemId == scenario.FirstItemId, Ct);
            db.Entry(reference).Property(value => value.TranslationsJson).CurrentValue =
                """{"es":{"text":"Archivo Centro"},"en":{"text":"Archived central supplier"}}""";
            return await db.SaveChangesAsync(Ct);
        });

        var records = $"/api/forms/definitions/{scenario.DefinitionId}/records";
        var path = records + "/filter-options/search";
        object Request(int page = 1, string? search = null) => new
        {
            dimension = "choice", fieldId = scenario.QuestionId, filter = new { states = new[] { "PendingApproval" } }, page, pageSize = 1, search,
        };
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostAsJsonAsync(path, Request(), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await denied.PostAsJsonAsync(path, Request(), Ct)).StatusCode);

        using var counts = await reader.PostAsJsonAsync(records + "/filter-counts/search", Request(), Ct);
        Assert.Equal(HttpStatusCode.OK, counts.StatusCode);
        var counted = Assert.Single((await counts.ReadJsonAsync()).GetProperty("items").EnumerateArray());
        Assert.Equal(0, counted.GetProperty("count").GetInt32());

        using var sql = factory.CaptureSqlCommands();
        using var firstPage = await reader.PostAsJsonAsync(path, Request(), Ct);
        Assert.Equal(HttpStatusCode.OK, firstPage.StatusCode);
        Assert.True(firstPage.Headers.CacheControl?.NoStore);
        var page = await firstPage.ReadJsonAsync();
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.True(page.GetProperty("hasNext").GetBoolean());
        AssertOption(page, scenario.FirstItemId, "Archived central supplier");
        var optionSql = sql.Commands.Where(command => command.CommandText.Contains("\"BusinessFormRecordReferences\"", StringComparison.Ordinal)).ToArray();
        Assert.Equal(2, optionSql.Length);
        var pagedSql = optionSql[1].CommandText;
        Assert.DoesNotMatch(@"(?i)\bcount\s*\(\s*\*\s*\)", pagedSql);
        Assert.DoesNotContain("\"BusinessFormRecordValues\"", pagedSql, StringComparison.Ordinal);

        using var secondPage = await reader.PostAsJsonAsync(path, Request(page: 2), Ct);
        Assert.Equal(HttpStatusCode.OK, secondPage.StatusCode);
        AssertOption(await secondPage.ReadJsonAsync(), scenario.SecondItemId, "South supplier");
        using var own = await first.PostAsJsonAsync(path, Request(), Ct);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        var ownPage = await own.ReadJsonAsync();
        Assert.Equal(1, ownPage.GetProperty("totalCount").GetInt32());
        AssertOption(ownPage, scenario.FirstItemId, "Archivo Centro");
        using var searched = await first.PostAsJsonAsync(path, Request(search: "Proveedor Sur"), Ct);
        Assert.Equal(HttpStatusCode.OK, searched.StatusCode);
        Assert.Empty((await searched.ReadJsonAsync()).GetProperty("items").EnumerateArray());
    }

    private static void AssertOption(JsonElement page, Guid id, string label)
    {
        var option = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal(id, option.GetProperty("id").GetGuid());
        Assert.Equal(label, option.GetProperty("label").GetString());
        Assert.Equal(2, option.EnumerateObject().Count());
    }
}
