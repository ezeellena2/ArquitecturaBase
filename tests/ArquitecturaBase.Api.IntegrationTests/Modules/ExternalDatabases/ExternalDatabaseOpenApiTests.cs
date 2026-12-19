using ArquitecturaBase.Api.IntegrationTests.Support;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

[Collection(ApiTestGroup.Name)]
public sealed class ExternalDatabaseOpenApiTests(ApiFactory factory)
{
    [Fact]
    public async Task Connection_operations_document_their_requests_responses_and_conflicts()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);
        var paths = document.GetProperty("paths");
        var collection = paths.GetProperty("/api/external-databases");
        var item = paths.GetProperty("/api/external-databases/{id}");
        var test = paths.GetProperty("/api/external-databases/{id}/test").GetProperty("post");
        var inspection = paths.GetProperty("/api/external-databases/server-certificate/inspection").GetProperty("post");

        Assert.Equal("ExternalDatabases", collection.GetProperty("get").GetProperty("tags")[0].GetString());
        Assert.True(collection.GetProperty("post").GetProperty("requestBody").GetProperty("content")
            .TryGetProperty("application/json", out _));
        Assert.True(collection.GetProperty("post").GetProperty("responses").TryGetProperty("201", out _));
        Assert.True(item.GetProperty("get").GetProperty("responses").TryGetProperty("200", out _));
        Assert.True(item.GetProperty("put").GetProperty("responses").TryGetProperty("400", out _));
        Assert.True(item.GetProperty("put").GetProperty("responses").TryGetProperty("409", out _));
        Assert.True(item.GetProperty("delete").GetProperty("responses").TryGetProperty("204", out _));
        var delete = item.GetProperty("delete");
        Assert.True(delete.GetProperty("responses").TryGetProperty("409", out _));
        Assert.Contains(delete.GetProperty("parameters").EnumerateArray(), parameter =>
            parameter.GetProperty("name").GetString() == "expectedRevision" &&
            parameter.GetProperty("in").GetString() == "query" && parameter.GetProperty("required").GetBoolean());
        Assert.True(test.GetProperty("responses").TryGetProperty("200", out _));
        Assert.True(test.GetProperty("responses").TryGetProperty("429", out _));
        Assert.True(inspection.GetProperty("responses").TryGetProperty("200", out _));
        Assert.True(inspection.GetProperty("responses").TryGetProperty("400", out _));
    }
}
