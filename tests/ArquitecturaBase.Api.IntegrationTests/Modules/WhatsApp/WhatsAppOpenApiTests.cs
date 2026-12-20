using ArquitecturaBase.Api.IntegrationTests.Support;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// La parte del módulo WhatsApp del documento OpenAPI (OpenApiTests): sus operaciones del perfil y del ingreso
/// llevan las etiquetas, los cuerpos y las respuestas como las del núcleo.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppOpenApiTests(ApiFactory factory)
{
    [Fact]
    public async Task The_connection_documents_opt_in_row_diagnoses_and_the_published_issue_code()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);
        var connection = document.GetProperty("paths").GetProperty("/api/whatsapp/settings/connection").GetProperty("get");
        var includeIssues = Assert.Single(connection.GetProperty("parameters").EnumerateArray(),
            parameter => string.Equals(parameter.GetProperty("name").GetString(), "includeIssues", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("query", includeIssues.GetProperty("in").GetString());
        Assert.False(includeIssues.TryGetProperty("required", out var required) && required.GetBoolean());
        // AB-361: «Volver a comprobar» pide lo de Meta otra vez; sin él, la lectura sale de lo último comprobado.
        var refresh = Assert.Single(connection.GetProperty("parameters").EnumerateArray(),
            parameter => string.Equals(parameter.GetProperty("name").GetString(), "refresh", StringComparison.OrdinalIgnoreCase));
        Assert.Equal("query", refresh.GetProperty("in").GetString());
        Assert.False(refresh.TryGetProperty("required", out var refreshRequired) && refreshRequired.GetBoolean());
        var responses = connection.GetProperty("responses");
        Assert.True(responses.TryGetProperty("400", out _));
        Assert.True(responses.TryGetProperty("429", out _));
        Assert.True(responses.TryGetProperty("503", out _));
        Assert.Equal("#/components/schemas/WhatsAppConnectionStatusResponse", responses.GetProperty("200")
            .GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        var schemas = document.GetProperty("components").GetProperty("schemas");
        var properties = schemas.GetProperty("WhatsAppConnectionStatusResponse").GetProperty("properties");
        Assert.True(properties.TryGetProperty("issueCode", out _));
        Assert.True(properties.TryGetProperty("issues", out _));
        var rows = schemas.GetProperty("WhatsAppConnectionIssues").GetProperty("properties");
        Assert.Equal(["accessToken", "businessAccount", "metaApp", "number", "webhook"],
            rows.EnumerateObject().Select(row => row.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_module_operations_are_documented_with_their_tags_bodies_and_responses()
    {
        var paths = (await OpenApiTests.ReadDocumentAsync(factory)).GetProperty("paths");

        var profileWhatsAppCode = paths.GetProperty("/api/me/whatsapp/code").GetProperty("post");
        Assert.Equal("Users", profileWhatsAppCode.GetProperty("tags")[0].GetString());
        Assert.True(profileWhatsAppCode.GetProperty("requestBody").GetProperty("content")
            .TryGetProperty("application/json", out _));
        Assert.True(profileWhatsAppCode.GetProperty("responses").TryGetProperty("202", out _));
        // El código al número verificado que confirma agregar un correo: sin cuerpo, 409 sin número verificado o con un
        // correo verificado.
        var confirmationCode = paths.GetProperty("/api/me/whatsapp/confirmation-code").GetProperty("post");
        Assert.Equal("Users", confirmationCode.GetProperty("tags")[0].GetString());
        Assert.True(confirmationCode.GetProperty("responses").TryGetProperty("202", out _));
        Assert.True(confirmationCode.GetProperty("responses").TryGetProperty("409", out _));
        var profileWhatsApp = paths.GetProperty("/api/me/whatsapp");
        Assert.Equal("Users", profileWhatsApp.GetProperty("put").GetProperty("tags")[0].GetString());
        Assert.True(profileWhatsApp.GetProperty("put").GetProperty("requestBody").GetProperty("content")
            .TryGetProperty("application/json", out _));
        Assert.True(profileWhatsApp.GetProperty("put").GetProperty("responses").TryGetProperty("204", out _));
        var profileChat = profileWhatsApp.GetProperty("get");
        Assert.Equal("Users", profileChat.GetProperty("tags")[0].GetString());
        Assert.True(profileChat.GetProperty("responses").GetProperty("200").GetProperty("content")
            .TryGetProperty("application/json", out _));

        var whatsAppLoginCode = paths.GetProperty("/account/login-code/whatsapp").GetProperty("post");
        Assert.Equal("Account", whatsAppLoginCode.GetProperty("tags")[0].GetString());
        Assert.True(whatsAppLoginCode.GetProperty("requestBody").GetProperty("content")
            .TryGetProperty("application/json", out _));
        Assert.True(whatsAppLoginCode.GetProperty("responses").TryGetProperty("202", out _));
    }
}
