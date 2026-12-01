using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// El alta de un pedido y los topes del diálogo por HTTP: permisos, apagado, validación, el tope por persona y un alta con
/// dos capturas que responde 202 y guarda el pedido con sus archivos. Ningún test llama a Jira: sin worker, el alta espera
/// sus 5 segundos en el reloj de los tests y responde «Enviando». Exportan los ejemplos del alta y de los topes.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskRequestEndpointsTests(ApiFactory factory)
{
    private const string Requests = "/api/helpdesk/requests";
    private const string Limits = "/api/helpdesk/limits";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 4, 5, 6];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_session_both_routes_answer_401_and_without_helpdesk_request_403()
    {
        using var anonymous = factory.CreateClient();
        using var anonymousLimits = await anonymous.GetAsync(Limits, Ct);
        using var anonymousCreate = await anonymous.PostAsync(Requests, Form(), Ct);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized), (anonymousLimits.StatusCode, anonymousCreate.StatusCode));

        using var outsider = await PersonAsync(factory, []);
        using var outsiderLimits = await outsider.GetAsync(Limits, Ct);
        using var outsiderCreate = await outsider.PostAsync(Requests, Form(), Ct);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (outsiderLimits.StatusCode, outsiderCreate.StatusCode));
    }

    [Fact]
    public async Task With_the_module_off_both_routes_answer_404()
    {
        await using var off = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));
        using var person = await PersonAsync(off, [HelpdeskPermissions.Request]);

        using var limits = await person.GetAsync(Limits, Ct);
        using var created = await person.PostAsync(Requests, Form(), Ct);

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (limits.StatusCode, created.StatusCode));
    }

    [Fact]
    public async Task An_invalid_request_answers_400_with_problem_details_and_the_fields()
    {
        using var person = await PersonAsync(factory, [HelpdeskPermissions.Request]);

        using var response = await person.PostAsync(Requests, Form(title: null, screenPath: "/forms?id=1"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.ReadJsonAsync();
        Assert.True(problem.TryGetProperty("traceId", out _));
        var errors = problem.GetProperty("errors");
        Assert.True(errors.TryGetProperty("title", out _));
        Assert.True(errors.TryGetProperty("screenPath", out _));
    }

    [Fact]
    public async Task Past_ten_requests_in_an_hour_a_person_gets_429_and_another_person_does_not()
    {
        using var person = await PersonAsync(factory, [HelpdeskPermissions.Request]);
        for (var request = 0; request < 10; request++)
        {
            using var counted = await person.PostAsync(Requests, Form(title: null), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, counted.StatusCode);
        }

        using var limited = await person.PostAsync(Requests, Form(title: null), Ct);
        using var other = await PersonAsync(factory, [HelpdeskPermissions.Request]);
        using var otherResponse = await other.PostAsync(Requests, Form(title: null), Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.True((await limited.ReadJsonAsync()).GetProperty("retryAfter").GetInt32() >= 1);
        Assert.Equal(HttpStatusCode.BadRequest, otherResponse.StatusCode);
    }

    [Fact]
    public async Task A_request_with_two_screenshots_answers_202_with_the_request_and_is_saved_with_its_files_and_the_account()
    {
        var files = new MemoryBrandFiles();
        await using var host = WithFiles(files);
        var (person, email) = await AccountAsync(host, [HelpdeskPermissions.Request], "Ana Pruebas");
        using var client = person;
        Guid? requestId = null;
        try
        {
            using var response = await SendWhileTheClockRunsAsync(client.PostAsync(Requests, Form(files: [Png, Jpeg]), Ct));
            await ResponseContractCapture.WriteAsync(response, "helpdesk-request-accepted", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            Assert.Null(response.Headers.Location);
            var body = await response.ReadJsonAsync();
            requestId = body.GetProperty("id").GetGuid();
            Assert.Equal(JsonValueKind.Null, body.GetProperty("ticketKey").ValueKind);
            Assert.Equal(("problem", "No guarda el formulario", "sending"),
                (body.GetProperty("type").GetString(), body.GetProperty("title").GetString(), body.GetProperty("state").GetString()));
            Assert.True(body.TryGetProperty("createdAtUtc", out _));

            var saved = await factory.ExecuteScopeAsync(async services =>
            {
                var db = services.GetRequiredService<ApplicationDbContext>();
                var request = await db.Set<HelpdeskRequest>().AsNoTracking().Include(x => x.Attachments).SingleAsync(x => x.Id == requestId, Ct);
                var ids = request.Attachments.OrderBy(x => x.Position).Select(x => x.StoredFileId).ToArray();
                var stored = await db.Set<StoredFile>().AsNoTracking().Where(file => ids.Contains(file.Id)).ToListAsync(Ct);
                return (request, stored: ids.Select(id => stored.Single(file => file.Id == id)).ToArray());
            });
            Assert.Equal(("Ana Pruebas", email, "/forms/123", HelpdeskRequestState.Sending),
                (saved.request.RequesterName, saved.request.RequesterEmail, saved.request.ScreenPath, saved.request.State));
            Assert.Equal(["image/png", "image/jpeg"], saved.stored.Select(file => file.ContentType));
            Assert.Equal([Png, Jpeg], saved.stored.Select(file => files.Objects[file.StorageKey]));
            Assert.All(saved.stored, file => Assert.Equal(saved.request.RequesterUserId, file.OwnerUserId));
        }
        finally
        {
            if (requestId is { } id) await RemoveAsync(id);
        }
    }

    [Fact]
    public async Task The_limits_answer_the_caps_of_the_dialog_and_the_version()
    {
        await using var host = WithFiles(new MemoryBrandFiles());
        using var person = await PersonAsync(host, [HelpdeskPermissions.Request]);
        using var withoutStorage = await PersonAsync(factory, [HelpdeskPermissions.Request]);

        using var response = await person.GetAsync(Limits, Ct);
        await ResponseContractCapture.WriteAsync(response, "helpdesk-limits", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
        using var withoutStorageResponse = await withoutStorage.GetAsync(Limits, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var limits = await response.ReadJsonAsync();
        var expectedVersion = HelpdeskAppVersion.Of(Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        Assert.Equal((5, 5L * 1024 * 1024, 120, 4000, expectedVersion),
            (limits.GetProperty("maxCaptures").GetInt32(), limits.GetProperty("maxCaptureBytes").GetInt64(),
                limits.GetProperty("maxTitleLength").GetInt32(), limits.GetProperty("maxDescriptionLength").GetInt32(),
                limits.GetProperty("version").GetString()));
        Assert.Equal(["image/png", "image/jpeg"], limits.GetProperty("acceptedTypes").EnumerateArray().Select(type => type.GetString()));
        Assert.Equal(0, (await withoutStorageResponse.ReadJsonAsync()).GetProperty("maxCaptures").GetInt32());
    }

    [Theory]
    [InlineData("1.0.0+0123456789abcdef0123456789abcdef01234567", "0123456789abcdef0123456789abcdef01234567")]
    [InlineData("1.0.0", "1.0.0")]
    [InlineData(null, "")]
    public void The_version_is_what_follows_the_plus_of_the_informational_version(string? informational, string expected)
    {
        Assert.Equal(expected, HelpdeskAppVersion.Of(informational));
    }

    [Fact]
    public async Task The_openapi_document_declares_the_accepted_creation_with_the_request_and_the_limits()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);
        var paths = document.GetProperty("paths");

        var created = paths.GetProperty(Requests).GetProperty("post").GetProperty("responses");
        Assert.False(created.TryGetProperty("200", out _));
        Assert.Equal("#/components/schemas/HelpdeskRequestResponse", Schema(created.GetProperty("202")));
        Assert.True(created.TryGetProperty("429", out _));
        var limits = paths.GetProperty(Limits).GetProperty("get").GetProperty("responses");
        Assert.Equal("#/components/schemas/HelpdeskLimitsResponse", Schema(limits.GetProperty("200")));
    }

    private static string? Schema(JsonElement response) =>
        response.GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString();

    // The creation waits for the ticket key on the test clock: it moves while the request is in flight.
    private async Task<HttpResponseMessage> SendWhileTheClockRunsAsync(Task<HttpResponseMessage> sending)
    {
        for (var step = 0; step < 600 && !sending.IsCompleted; step++)
        {
            factory.Clock.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(50, Ct);
        }

        return await sending;
    }

    private static MultipartFormDataContent Form(string? title = "No guarda el formulario", string screenPath = "/forms/123",
        IReadOnlyList<byte[]>? files = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent("problem"), "type" },
            { new StringContent("Al tocar Guardar no pasa nada."), "description" },
            { new StringContent("Formularios"), "screenName" },
            { new StringContent(screenPath), "screenPath" },
            { new StringContent("00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01"), "lastTraceId" },
        };
        if (title is not null) form.Add(new StringContent(title), "title");
        foreach (var (content, index) in (files ?? []).Select((content, index) => (content, index)))
        {
            var file = new ByteArrayContent(content);
            // The declared type is ignored: the server reads the bytes.
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(file, "files", $"captura-{index}.bin");
        }

        return form;
    }

    private async Task<HttpClient> PersonAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions) =>
        (await AccountAsync(api, permissions, null)).Client;

    // The account is created in the database of the shared factory, which the hosts made with WithWebHostBuilder also use.
    private async Task<(HttpClient Client, string Email)> AccountAsync(WebApplicationFactory<Program> api,
        IReadOnlyCollection<string> permissions, string? displayName)
    {
        var email = TestEmails.Unique("helpdesk");
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(email).Value, null, false, displayName, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, email);
    }

    private WebApplicationFactory<Program> WithFiles(MemoryBrandFiles files) => factory.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPrivateFileStore>();
            services.AddSingleton<IPrivateFileStore>(files);
        }));

    private Task RemoveAsync(Guid requestId) => factory.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var request = await db.Set<HelpdeskRequest>().Include(x => x.Attachments).SingleAsync(x => x.Id == requestId, Ct);
        var ids = request.Attachments.Select(x => x.StoredFileId).ToArray();
        db.Remove(request);
        await db.SaveChangesAsync(Ct);
        db.RemoveRange(await db.Set<StoredFile>().Where(file => ids.Contains(file.Id)).ToListAsync(Ct));
    });
}
