using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.Extensions.DependencyInjection;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

public sealed partial class FormPublicationEndpointsTests
{
    [Fact]
    public async Task Reload_recovers_publication_state_and_discloses_an_open_request_only_to_whoever_can_publish()
    {
        using var actor = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
        var saved = await CreateAsync(actor, Payload("Reload publication"));
        var id = saved.GetProperty("definition").GetProperty("id").GetGuid();
        await using var host = PublicationHost(); using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, actor.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        var attempt = await PublicationAttemptAsync(client, id, saved);
        using var accepted = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publications", attempt, Ct);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var receipt = await accepted.ReadJsonAsync();
        using var reloaded = await client.GetAsync($"/api/forms/definitions/{id}", Ct);
        var detail = await reloaded.ReadJsonAsync();
        var publication = detail.GetProperty("publication");
        Assert.Equal("Accepted", publication.GetProperty("displayState").GetString());
        Assert.Equal(JsonValueKind.Null, publication.GetProperty("activeVersion").ValueKind);
        Assert.Equal(receipt.GetProperty("requestId").GetGuid(), publication.GetProperty("currentOperation").GetProperty("requestId").GetGuid());
        Assert.Null(accepted.Headers.Location);
        Assert.Equal(receipt.GetProperty("recoveryPath").GetString(), publication.GetProperty("currentOperation").GetProperty("recoveryPath").GetString());
        Assert.True(detail.GetProperty("capabilities").GetProperty("canPublish").GetBoolean());
        Assert.False(detail.GetProperty("capabilities").GetProperty("canPreview").GetBoolean());
        using (var reader = await OperatorAsync([BusinessFormsPermissions.Read]))
        {
            using var other = await reader.GetAsync($"/api/forms/definitions/{id}", Ct);
            var visible = (await other.ReadJsonAsync()).GetProperty("publication");
            Assert.Equal("Accepted", visible.GetProperty("displayState").GetString());
            Assert.Equal(JsonValueKind.Null, visible.GetProperty("currentOperation").GetProperty("requestId").ValueKind);
            Assert.Equal(JsonValueKind.Null, visible.GetProperty("currentOperation").GetProperty("recoveryPath").ValueKind);
            Assert.DoesNotContain(receipt.GetProperty("requestId").GetGuid().ToString(), visible.GetRawText(), StringComparison.Ordinal);
        }
        // F3: whoever can publish learns the open operation, so someone else can discard a stuck publication.
        using (var publisher = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Publish]))
        {
            using var other = await publisher.GetAsync($"/api/forms/definitions/{id}", Ct);
            var visible = (await other.ReadJsonAsync()).GetProperty("publication");
            Assert.Equal("Accepted", visible.GetProperty("displayState").GetString());
            Assert.Equal(receipt.GetProperty("requestId").GetGuid(), visible.GetProperty("currentOperation").GetProperty("requestId").GetGuid());
        }
        using var listed = await client.GetAsync("/api/forms/definitions?search=" + saved.GetProperty("definition").GetProperty("prefix").GetString(), Ct);
        Assert.Equal("Accepted", (await listed.ReadJsonAsync()).GetProperty("items")[0].GetProperty("displayState").GetString());
    }

    [Fact]
    public async Task A_new_pending_or_failed_publication_preserves_the_previous_active_version_and_the_published_filter()
    {
        using var actor = await OperatorAsync([BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
        var saved = await CreateAsync(actor, Payload("Publication history"));
        var id = saved.GetProperty("definition").GetProperty("id").GetGuid();
        await using var host = PublicationHost(); using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, actor.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        var firstAttempt = await PublicationAttemptAsync(client, id, saved);
        using var first = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publications", firstAttempt, Ct);
        var firstReceipt = await first.ReadJsonAsync();
        using (var scope = host.Services.CreateScope())
        {
            var dispatch = scope.ServiceProvider.GetRequiredService<IFormPublicationDispatchService>();
            var work = (await dispatch.ReserveAsync(firstReceipt.GetProperty("operationId").GetGuid(), Ct)).Value!;
            var response = new StructuredFormPublicationResponse(work.OperationId, id, work.VersionId, work.Manifest.PublicationFingerprint, "Published", "Verify", [], null, false);
            Assert.True((await dispatch.CompleteAsync(work, [new("test", response)], Ct)).IsSuccess);
        }
        var channel = Assert.IsType<ReadyStructuredFormChannel>(Assert.Single(host.Services.GetServices<IStructuredFormChannel>()));
        channel.PreviewLifetime = TimeSpan.Zero;
        using var expired = await client.GetAsync($"/api/forms/definitions/{id}/versions/{firstReceipt.GetProperty("versionId").GetGuid()}/preview?culture=es", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode); Assert.True(expired.Headers.CacheControl!.NoStore);
        var problem = await expired.ReadJsonAsync(); Assert.Equal("Forms.Preview.Expired", problem.GetProperty("code").GetString());
        Assert.False(problem.TryGetProperty("url", out _));
        channel.PreviewLifetime = TimeSpan.FromMinutes(5);
        using var renewed = await client.GetAsync($"/api/forms/definitions/{id}/versions/{firstReceipt.GetProperty("versionId").GetGuid()}/preview?culture=es", Ct);
        Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
        using var edited = await client.PutAsJsonAsync($"/api/forms/definitions/{id}/draft", EditPayload(saved), Ct);
        var secondAttempt = await PublicationAttemptAsync(client, id, await edited.ReadJsonAsync());
        using var second = await client.PostAsJsonAsync($"/api/forms/definitions/{id}/publications", secondAttempt, Ct);
        Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
        var secondReceipt = await second.ReadJsonAsync();
        foreach (var state in new[] { "Accepted", "Failed" })
        {
            if (state == "Failed")
            {
                using var scope = host.Services.CreateScope(); var dispatch = scope.ServiceProvider.GetRequiredService<IFormPublicationDispatchService>();
                var work = (await dispatch.ReserveAsync(secondReceipt.GetProperty("operationId").GetGuid(), Ct)).Value!;
                var response = new StructuredFormPublicationResponse(work.OperationId, id, work.VersionId, work.Manifest.PublicationFingerprint, "Failed", "Validation", [], null, false);
                Assert.True((await dispatch.CompleteAsync(work, [new("test", response)], Ct)).IsSuccess);
            }
            using var reloaded = await client.GetAsync($"/api/forms/definitions/{id}", Ct);
            var publication = (await reloaded.ReadJsonAsync()).GetProperty("publication");
            Assert.Equal(state, publication.GetProperty("displayState").GetString());
            Assert.Equal(firstReceipt.GetProperty("versionId").GetGuid(), publication.GetProperty("activeVersion").GetProperty("versionId").GetGuid());
            var search = saved.GetProperty("definition").GetProperty("prefix").GetString();
            using var listed = await client.GetAsync("/api/forms/definitions?publicationFilter=Published&search=" + search, Ct);
            var row = (await listed.ReadJsonAsync()).GetProperty("items")[0];
            Assert.Equal(state, row.GetProperty("displayState").GetString()); Assert.Equal(1, row.GetProperty("activeVersionNumber").GetInt64());
            Assert.Equal(1, await ListedTotalAsync("Published")); Assert.Equal(0, await ListedTotalAsync("Drafts"));

            async Task<int> ListedTotalAsync(string filter)
            {
                using var counted = await client.GetAsync($"/api/forms/definitions?publicationFilter={filter}&search={search}", Ct);
                return (await counted.ReadJsonAsync()).GetProperty("totalCount").GetInt32();
            }
        }
    }

    // VO1-A (2026-11-06): the official preview is gone through like on the phone, so the channel gets sample options of each catalog
    // list: the first twenty, in order and in the culture asked for.
    [Fact]
    public async Task Official_preview_gives_the_channel_sample_options_of_each_catalog_list()
    {
        using var writer = await OperatorAsync([BusinessFormsPermissions.CatalogsRead, BusinessFormsPermissions.CatalogsManage,
            BusinessFormsPermissions.Read, BusinessFormsPermissions.Manage, BusinessFormsPermissions.Publish]);
        await using var host = PublicationHost();
        using var client = DeactivationClient(host, writer, "es");
        var unique = "PreviewOptions" + Guid.NewGuid().ToString("N")[..10];
        using var catalog = await client.PostAsJsonAsync("/api/forms/catalogs", new
        {
            name = new { es = unique, en = unique }, description = new { es = "Vista", en = "Preview" },
            items = Enumerable.Range(0, 22).Select(index => new { localId = "o" + index, code = "C" + index,
                text = new { es = "Opción " + index, en = "Option " + index }, detail = new { es = (string?)null, en = (string?)null }, isActive = true }).ToArray(),
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, catalog.StatusCode);
        var catalogId = (await catalog.ReadJsonAsync()).GetProperty("catalog").GetProperty("id").GetGuid();
        var form = Payload(unique);
        form["draft"]!["fields"] = new JsonArray(new JsonObject
        {
            ["localId"] = "article", ["type"] = "choice", ["required"] = true,
            ["label"] = new JsonObject { ["es"] = "Artículo", ["en"] = "Article" }, ["source"] = new JsonObject { ["catalog"] = catalogId },
        });
        var saved = await CreateAsync(client, form);
        var definitionId = saved.GetProperty("definition").GetProperty("id").GetGuid();
        var attempt = await PublicationAttemptAsync(client, definitionId, saved);
        using var accepted = await client.PostAsJsonAsync($"/api/forms/definitions/{definitionId}/publications", attempt, Ct);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var receipt = await accepted.ReadJsonAsync();
        await CompletePublicationAsync(host, receipt.GetProperty("operationId").GetGuid(), definitionId);

        using var preview = await client.GetAsync($"/api/forms/definitions/{definitionId}/versions/{receipt.GetProperty("versionId").GetGuid()}/preview?culture=en", Ct);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var channel = Assert.IsType<ReadyStructuredFormChannel>(Assert.Single(host.Services.GetServices<IStructuredFormChannel>()));
        var offer = Assert.Single(channel.LastPreviewQuery!.Catalogs!);
        Assert.Equal(catalogId, offer.CatalogId);
        Assert.Equal("Article", offer.Label);
        Assert.Equal(Enumerable.Range(0, 20).Select(index => "Option " + index), offer.Options.Select(option => option.Text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("?culture=fr")]
    [InlineData("?culture=es-AR")]
    public async Task Official_preview_requires_an_explicit_supported_culture(string query)
    {
        using var actor = await OperatorAsync([BusinessFormsPermissions.Read]);
        using var response = await actor.GetAsync($"/api/forms/definitions/{Guid.NewGuid()}/versions/{Guid.NewGuid()}/preview" + query, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.True((await response.ReadJsonAsync()).GetProperty("errors").TryGetProperty("culture", out _));
    }
}
