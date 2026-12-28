using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;
namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;
public sealed partial class FormDraftEndpointsTests
{
    private static readonly JsonSerializerOptions UnicodeRequestOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    [Fact]
    public async Task A_unicode_draft_within_the_request_budget_keeps_its_protected_receipt_and_replays_exact_text()
    {
        using var client = await OperatorAsync(["formtemplates.read", "formtemplates.manage"]); var payload = Payload("Unicode result budget proof");
        var fields = new JsonArray();
        for (var i = 0; i < 40; i++)
        {
            var choices = new JsonArray(); for (var j = 0; j < 50; j++) choices.Add(new JsonObject
                { ["localId"] = "o" + j, ["label"] = new JsonObject { ["es"] = new string('漢', 70) + j } });
            fields.Add(new JsonObject { ["localId"] = "f" + i, ["type"] = "choice", ["label"] = new JsonObject { ["es"] = "Question " + i }, ["options"] = choices });
        }
        payload["draft"]!["fields"] = fields;
        var json = JsonSerializer.Serialize(payload, UnicodeRequestOptions);
        Assert.InRange(Encoding.UTF8.GetByteCount(json), 1, 524288);
        using var response = await client.PostAsync("/api/forms/definitions", new StringContent(json, Encoding.UTF8, "application/json"), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var saved = await response.ReadJsonAsync();
        var savedFields = saved.GetProperty("definition").GetProperty("draft").GetProperty("fields");
        Assert.Equal(40, savedFields.GetArrayLength());
        Assert.All(savedFields.EnumerateArray(), field => Assert.Equal(50, field.GetProperty("options").GetArrayLength()));
        Assert.Equal(new string('漢', 70) + "0", savedFields[0].GetProperty("options")[0].GetProperty("label").GetProperty("es").GetString());
        var requestId = Guid.Parse(payload["requestId"]!.GetValue<string>());
        var protectedBytes = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormDraftChange>()
            .Where(change => change.RequestId == requestId).Select(change => change.ProtectedResult!.Length).SingleAsync(Ct));
        Assert.InRange(protectedBytes, 1, 1048576);
        using var recovered = await client.GetAsync("/api/forms/draft-changes/" + payload["requestId"]!.GetValue<string>(), Ct);
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(saved.GetRawText()), JsonNode.Parse((await recovered.ReadJsonAsync()).GetProperty("result").GetRawText())));
        using var replay = await client.PostAsync("/api/forms/definitions", new StringContent(json, Encoding.UTF8, "application/json"), Ct);
        Assert.Equal(HttpStatusCode.Created, replay.StatusCode);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(saved.GetRawText()), JsonNode.Parse((await replay.ReadJsonAsync()).GetRawText())));
        using var list = await client.GetAsync("/api/forms/definitions?search=Unicode%20result%20budget%20proof", Ct);
        Assert.Equal(1, (await list.ReadJsonAsync()).GetProperty("totalCount").GetInt32());
    }
    [Fact]
    public async Task Openapi_declares_draft_check_acceptance_and_status_operations_with_problem_schemas()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory); var paths = document.GetProperty("paths");
        // Correcting and voiding (Etapa 3) add four: opening a correction, its options, saving it and voiding. Choosing first by
        // a field (LD1-A) adds two: the values of a question, while loading and while correcting. The library (BI1-A) adds two,
        // listing and adding, and folders (CP1-A to CP5-A) eleven: the tree, create, update, deletion count, delete, the menu
        // place, the menu, and reading and saving the folders of a form and of a catalog. Importing the spreadsheet a proposal of
        // the assistant mapped (Stage 2) adds three: its review, applying it and the import a created catalog has pending.
        // The invoice (ARCA stage 3) adds four: the «¿La emito?» before sending and its confirmation, and «Completar con ARCA»
        // (whether a catalog offers it, and the lookup). The dashboard of a form (DOC7-A) adds one, its search, and the reading
        // of documents (DOC1) one, «Cómo viene leyendo». The inbox «Documentos recibidos» (DOC5-A) adds ten: the search, its counts,
        // the detail, the file, discarding, reopening, changing the form and its extraction, passing it to the form and the options
        // of a long list. «Armar formulario con la IA» (DOC6) adds three: asking for a proposal, reading it and creating its draft.
        // Discarding a stuck publication (F3) adds one, and reviewing a topic of «Formularios que faltan» (F7) another. The folders
        // of the side menu (CM1 to CM6) leave one more, and Configuración › Formularios (RC4-A) adds two: reading and saving it.
        // BC1-A adds catalog deletion. EC-4 adds paginated form choices for folders and filter options without counts.
        // EC-7 adds per-question condition choice pages and the separate total of missing person data. AB-362 adds the sample
        // people of a Filters catalog, a page at a time and apart from its columns. The emojis (IW1-B) add two: the one of a form
        // and the one of a catalog. AB-414 takes one away: the counts of the forms list, GET /api/forms/definitions/facets.
        Assert.Equal(134, paths.EnumerateObject().Where(path => path.Name.StartsWith("/api/forms/", StringComparison.Ordinal))
            .Sum(path => path.Value.EnumerateObject().Count(operation => operation.Name is "get" or "post" or "put" or "delete")));
        foreach (var (path, method) in new[] { ("/api/forms/folders/form-choices", "get"), ("/api/forms/catalog-filter-samples", "get"),
            ("/api/forms/definitions/{id}/records/filter-options/search", "post"),
            ("/api/forms/definitions/{id}/rules/options/{fieldId}", "get"),
            ("/api/forms/definitions/{id}/suggestions/options/{fieldId}", "get"),
            ("/api/forms/person-data/missing", "get") })
        {
            var body = paths.GetProperty(path).GetProperty(method).GetProperty("responses").GetProperty("200");
            Assert.True(body.GetProperty("content").GetProperty("application/json").TryGetProperty("schema", out _));
        }
        // Creating from a Home proposal (IA2): 201 with what it created, problems for invalid, unavailable and replaced, and the status.
        foreach (var (path, schema) in new[] { ("/api/forms/definitions/assistant-proposals", "FormDraftAssistantProposalResponse"),
            ("/api/forms/catalogs/assistant-proposals", "FormCatalogAssistantProposalResponse") })
        {
            var creation = paths.GetProperty(path).GetProperty("post").GetProperty("responses");
            Assert.Equal("#/components/schemas/" + schema, creation.GetProperty("201").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
            foreach (var status in new[] { "400", "404", "409" })
                Assert.Equal("#/components/schemas/ProblemDetails", creation.GetProperty(status).GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
            Assert.Equal("#/components/schemas/" + schema, paths.GetProperty(path + "/{proposalId}").GetProperty("get").GetProperty("responses").GetProperty("200")
                .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        }
        foreach (var (suffix, contentType) in new[] { ("thumbnail", "image/jpeg"), ("content", "application/octet-stream") })
        {
            var file = paths.GetProperty("/api/forms/records/{recordId}/files/{fileId}/" + suffix).GetProperty("get");
            Assert.True(file.GetProperty("responses").GetProperty("200").GetProperty("content").TryGetProperty(contentType, out _));
        }
        foreach (var suffix in new[] { "import-previews", "imports" })
        {
            var operation = paths.GetProperty("/api/forms/catalogs/{id}/" + suffix).GetProperty("post");
            Assert.True(operation.GetProperty("requestBody").GetProperty("content").TryGetProperty("multipart/form-data", out _));
            foreach (var status in new[] { "400", "401", "403", "404", "409", "429", "500" })
                Assert.Equal("#/components/schemas/ProblemDetails", operation.GetProperty("responses").GetProperty(status).GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
        }
        foreach (var (suffix, schema) in new[] { ("assistant-import-previews", "FormCatalogImportPreviewResponse"), ("assistant-imports", "FormCatalogSaveResponse") })
        {
            var operation = paths.GetProperty("/api/forms/catalogs/{id}/" + suffix).GetProperty("post");
            Assert.True(operation.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
            Assert.Equal("#/components/schemas/" + schema, operation.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
            foreach (var status in new[] { "400", "401", "403", "404", "409", "429", "500" })
                Assert.Equal("#/components/schemas/ProblemDetails", operation.GetProperty("responses").GetProperty(status).GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
        }
        var assistantImport = paths.GetProperty("/api/forms/catalogs/{id}/assistant-import").GetProperty("get").GetProperty("responses");
        Assert.Equal("#/components/schemas/FormCatalogAssistantImportResponse", assistantImport.GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        foreach (var status in new[] { "401", "403", "404", "429", "500" })
            Assert.Equal("#/components/schemas/ProblemDetails", assistantImport.GetProperty(status).GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
        Assert.False(assistantImport.TryGetProperty("409", out _));
        var catalogExport = paths.GetProperty("/api/forms/catalogs/{id}/export").GetProperty("get");
        Assert.True(catalogExport.GetProperty("responses").GetProperty("200").GetProperty("content").TryGetProperty("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", out _));
        Assert.False(paths.TryGetProperty("/api/forms/navigation", out _));
        Assert.False(paths.TryGetProperty("/api/forms/approvals/options", out _));
        Assert.True(paths.GetProperty("/api/forms/overview").GetProperty("get").GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").TryGetProperty("schema", out _));
        var recordNavigation = paths.GetProperty("/api/forms/definitions/{definitionId}/records/{recordId}/navigation").GetProperty("post");
        Assert.True(recordNavigation.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
        Assert.Equal("#/components/schemas/FormRecordNavigationResponse", recordNavigation.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        foreach (var status in new[] { "400", "401", "403", "404", "429", "500" })
            Assert.Equal("#/components/schemas/ProblemDetails", recordNavigation.GetProperty("responses").GetProperty(status).GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
        var continuation = paths.GetProperty("/api/forms/approvals/{id}/continuation").GetProperty("get");
        Assert.Equal("#/components/schemas/FormApprovalContinuationResponse", continuation.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        foreach (var status in new[] { "400", "401", "403", "404", "429", "500" })
            Assert.Equal("#/components/schemas/ProblemDetails", continuation.GetProperty("responses").GetProperty(status).GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
        var recipientRetry = paths.GetProperty("/api/forms/records/{recordId}/actions/{runId}/recipients/{recipientUserId}/retry").GetProperty("post");
        Assert.True(recipientRetry.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
        Assert.Equal("#/components/schemas/FormWorkflowResponse", recipientRetry.GetProperty("responses").GetProperty("202").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        foreach (var status in new[] { "400", "404", "409" })
            Assert.Equal("#/components/schemas/ProblemDetails", recipientRetry.GetProperty("responses").GetProperty(status).GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
        var deactivation = paths.GetProperty("/api/forms/definitions/{id}/deactivation");
        foreach (var verb in new[] { "get", "post" })
            Assert.True(deactivation.GetProperty(verb).GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").TryGetProperty("schema", out _));
        Assert.True(deactivation.GetProperty("post").GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
        var delete = paths.GetProperty("/api/forms/definitions/{id}").GetProperty("delete");
        Assert.True(delete.GetProperty("responses").TryGetProperty("204", out _));
        Assert.True(delete.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
        Assert.Equal("#/components/schemas/ProblemDetails", delete.GetProperty("responses").GetProperty("409").GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
        var check = paths.GetProperty("/api/forms/definitions/{id}/publication-checks").GetProperty("post");
        Assert.True(check.GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").TryGetProperty("schema", out _));
        Assert.True(check.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
        var accept = paths.GetProperty("/api/forms/definitions/{id}/publications").GetProperty("post");
        Assert.True(accept.GetProperty("responses").GetProperty("202").GetProperty("content").GetProperty("application/json").TryGetProperty("schema", out _));
        Assert.True(paths.GetProperty("/api/forms/definitions/{id}/publications/{requestId}").GetProperty("get")
            .GetProperty("responses").GetProperty("200").GetProperty("content").GetProperty("application/json").TryGetProperty("schema", out _));
        var preview = paths.GetProperty("/api/forms/definitions/{id}/versions/{versionId}/preview").GetProperty("get");
        Assert.Contains(preview.GetProperty("parameters").EnumerateArray(), parameter => parameter.GetProperty("name").GetString() == "culture" && parameter.GetProperty("in").GetString() == "query");
        Assert.Equal("#/components/schemas/ProblemDetails", preview.GetProperty("responses").GetProperty("400").GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
        var create = paths.GetProperty("/api/forms/definitions").GetProperty("post"); Assert.Equal("Forms", create.GetProperty("tags")[0].GetString());
        Assert.True(create.GetProperty("requestBody").GetProperty("content").TryGetProperty("application/json", out _));
        Assert.True(create.GetProperty("responses").GetProperty("201").GetProperty("content").GetProperty("application/json").TryGetProperty("schema", out _));
        foreach (var operation in new[] { create, paths.GetProperty("/api/forms/definitions/{id}/draft").GetProperty("put"), paths.GetProperty("/api/forms/draft-changes/{requestId}").GetProperty("get") })
            Assert.Equal("#/components/schemas/ProblemDetails", operation.GetProperty("responses").GetProperty("410").GetProperty("content").GetProperty("application/problem+json").GetProperty("schema").GetProperty("$ref").GetString());
    }
}
