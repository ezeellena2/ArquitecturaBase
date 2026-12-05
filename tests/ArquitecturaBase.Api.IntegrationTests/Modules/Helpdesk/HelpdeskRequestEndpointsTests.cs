using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Files;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using Azure;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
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
/// sus 5 segundos en el reloj de los tests y responde «Enviando». Exportan los ejemplos del alta y de los topes, con
/// <c>classifies</c> (la IA disponible) y sin él.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskRequestEndpointsTests(ApiFactory factory)
{
    private const string Requests = "/api/helpdesk/requests";
    private const string Videos = "/api/helpdesk/videos";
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
        using var anonymousVideos = await anonymous.PostAsync(Videos, content: null, Ct);
        Assert.Equal(
            (HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized, HttpStatusCode.Unauthorized),
            (anonymousLimits.StatusCode, anonymousCreate.StatusCode, anonymousVideos.StatusCode));

        using var outsider = await PersonAsync(factory, []);
        using var outsiderLimits = await outsider.GetAsync(Limits, Ct);
        using var outsiderCreate = await outsider.PostAsync(Requests, Form(), Ct);
        using var outsiderVideos = await outsider.PostAsync(Videos, content: null, Ct);
        Assert.Equal(
            (HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden),
            (outsiderLimits.StatusCode, outsiderCreate.StatusCode, outsiderVideos.StatusCode));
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
        using var video = await person.PostAsync(Videos, content: null, Ct);

        Assert.Equal(
            (HttpStatusCode.NotFound, HttpStatusCode.NotFound, HttpStatusCode.NotFound),
            (limits.StatusCode, created.StatusCode, video.StatusCode));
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
    public async Task A_video_uploaded_with_a_grant_to_azurite_is_accepted_on_creation_and_saved_with_its_stored_file_while_a_foreign_key_answers_400()
    {
        await using var emulator = new AzuriteFixture();
        await emulator.StartAsync(Ct);

        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("FileStorage:Enabled", "true")
            .UseSetting("FileStorage:ContentContainer", "files-content")
            .UseSetting("FileStorage:CredentialMode", "ConnectionString")
            .UseSetting("FileStorage:ConnectionString", emulator.ConnectionString));

        var (person, _, userId) = await AccountWithIdAsync(host, [HelpdeskPermissions.Request], "Ana Pruebas");
        using var client = person;
        Guid? requestId = null;
        try
        {
            using var grantResponse = await client.PostAsync(Videos, content: null, Ct);
            Assert.Equal(HttpStatusCode.OK, grantResponse.StatusCode);
            var grant = await grantResponse.ReadJsonAsync();
            var videoKey = grant.GetProperty("key").GetString()!;
            var uploadUrl = new Uri(grant.GetProperty("uploadUrl").GetString()!);

            byte[] part1 = [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p'];
            byte[] part2 = [(byte)'m', (byte)'p', (byte)'4', (byte)'2', 10, 20, 30, 40];
            string block1 = Convert.ToBase64String("block-0001"u8);
            string block2 = Convert.ToBase64String("block-0002"u8);

            var blockBlob = new BlockBlobClient(uploadUrl);
            await using (var s1 = new MemoryStream(part1)) await blockBlob.StageBlockAsync(block1, s1, cancellationToken: Ct);
            await using (var s2 = new MemoryStream(part2)) await blockBlob.StageBlockAsync(block2, s2, cancellationToken: Ct);
            await blockBlob.CommitBlockListAsync(
                [block1, block2],
                new CommitBlockListOptions { Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All } },
                Ct);

            // Another person cannot claim Ana's uploaded videoKey.
            using var other = await PersonAsync(host, [HelpdeskPermissions.Request]);
            using var foreignAttempt = await other.PostAsync(Requests, Form(videoKey: videoKey), Ct);
            Assert.Equal(HttpStatusCode.BadRequest, foreignAttempt.StatusCode);
            var foreignProblem = await foreignAttempt.ReadJsonAsync();
            Assert.Equal(HelpdeskRequestErrors.VideoKeyInvalid.Code, foreignProblem.GetProperty("code").GetString());
            Assert.True(foreignProblem.GetProperty("errors").TryGetProperty("videoKey", out _));

            // Ana submits the request with her videoKey and a screenshot.
            using var createdResponse = await SendWhileTheClockRunsAsync(client.PostAsync(Requests, Form(files: [Png], videoKey: videoKey), Ct));
            Assert.Equal(HttpStatusCode.Accepted, createdResponse.StatusCode);
            requestId = (await createdResponse.ReadJsonAsync()).GetProperty("id").GetGuid();

            var saved = await factory.ExecuteScopeAsync(async services =>
            {
                var db = services.GetRequiredService<ApplicationDbContext>();
                var request = await db.Set<HelpdeskRequest>().AsNoTracking().Include(x => x.Attachments).SingleAsync(x => x.Id == requestId, Ct);
                var video = request.VideoFileId is { } videoId
                    ? await db.Set<StoredFile>().AsNoTracking().SingleAsync(file => file.Id == videoId, Ct)
                    : null;
                return (request, video);
            });

            Assert.NotNull(saved.video);
            Assert.Equal((userId, "video.mp4", "video/mp4", (long)(part1.Length + part2.Length), videoKey),
                (saved.video.OwnerUserId, saved.video.Name, saved.video.ContentType, saved.video.Size, saved.video.StorageKey));
            Assert.Single(saved.request.Attachments);
        }
        finally
        {
            if (requestId is { } id) await RemoveAsync(id);
        }
    }

    [Fact]
    public async Task Video_upload_answers_409_without_storage_200_with_the_person_key_when_enabled_and_429_past_ten_in_an_hour()
    {
        using var withoutStorage = await PersonAsync(factory, [HelpdeskPermissions.Request]);
        using var conflict = await withoutStorage.PostAsync(Videos, content: null, Ct);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(HelpdeskRequestErrors.VideoStorageUnavailable.Code, (await conflict.ReadJsonAsync()).GetProperty("code").GetString());

        await using var host = WithGrantIssuer();
        var (person, _, userId) = await AccountWithIdAsync(host, [HelpdeskPermissions.Request], "Ana Pruebas");
        using var client = person;

        using var first = await client.PostAsync(Videos, content: null, Ct);
        await ResponseContractCapture.WriteAsync(first, "helpdesk-video-upload", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        var grant = await first.ReadJsonAsync();
        var key = grant.GetProperty("key").GetString();
        Assert.NotNull(key);
        Assert.StartsWith($"helpdesk/videos/{userId:D}/", key, StringComparison.Ordinal);
        Assert.Contains(key, grant.GetProperty("uploadUrl").GetString(), StringComparison.Ordinal);
        Assert.True(grant.TryGetProperty("expiresAtUtc", out _));

        for (var upload = 1; upload < 10; upload++)
        {
            using var allowed = await client.PostAsync(Videos, content: null, Ct);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        }

        using var limited = await client.PostAsync(Videos, content: null, Ct);
        using var other = await PersonAsync(host, [HelpdeskPermissions.Request]);
        using var otherResponse = await other.PostAsync(Videos, content: null, Ct);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
        Assert.True((await limited.ReadJsonAsync()).GetProperty("retryAfter").GetInt32() >= 1);
        Assert.Equal(HttpStatusCode.OK, otherResponse.StatusCode);
    }

    [Fact]
    public async Task The_limits_answer_the_caps_of_the_dialog_and_the_version()
    {
        // The AI of the installation is not configured: the exported limits are the ones without `classifies`.
        await using var host = WithFiles(new MemoryBrandFiles(), new SimulatedAssistant(factory.Clock) { Availability = "notConfigured" });
        using var person = await PersonAsync(host, [HelpdeskPermissions.Request]);
        using var withoutStorage = await PersonAsync(factory, [HelpdeskPermissions.Request]);

        using var response = await person.GetAsync(Limits, Ct);
        await ResponseContractCapture.WriteAsync(response, "helpdesk-limits", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
        using var withoutStorageResponse = await withoutStorage.GetAsync(Limits, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var limits = await response.ReadJsonAsync();
        var expectedVersion = HelpdeskAppVersion.Of(Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        Assert.Equal((5, 5L * 1024 * 1024, 100L * 1024 * 1024, 300, 120, 4000, expectedVersion),
            (limits.GetProperty("maxCaptures").GetInt32(), limits.GetProperty("maxCaptureBytes").GetInt64(),
                limits.GetProperty("maxVideoBytes").GetInt64(), limits.GetProperty("maxRecordingSeconds").GetInt32(),
                limits.GetProperty("maxTitleLength").GetInt32(), limits.GetProperty("maxDescriptionLength").GetInt32(),
                limits.GetProperty("version").GetString()));
        Assert.Equal(["image/png", "image/jpeg"], limits.GetProperty("acceptedTypes").EnumerateArray().Select(type => type.GetString()));
        Assert.Equal(["video/mp4", "video/quicktime", "video/webm"], limits.GetProperty("videoTypes").EnumerateArray().Select(type => type.GetString()));
        Assert.False(limits.TryGetProperty("classifies", out _));

        var offLimits = await withoutStorageResponse.ReadJsonAsync();
        // Without private storage there is no video: its caps and types are not sent (AB-257), as classifies only when true.
        Assert.Equal(0, offLimits.GetProperty("maxCaptures").GetInt32());
        Assert.False(offLimits.TryGetProperty("maxVideoBytes", out _) || offLimits.TryGetProperty("maxRecordingSeconds", out _)
            || offLimits.TryGetProperty("videoTypes", out _));
    }

    [Fact]
    public async Task The_limits_say_that_the_installation_classifies_the_requests_only_while_its_ai_is_available()
    {
        var assistant = new SimulatedAssistant(factory.Clock);
        await using var host = WithFiles(new MemoryBrandFiles(), assistant);
        using var person = await PersonAsync(host, [HelpdeskPermissions.Request]);

        using var available = await person.GetAsync(Limits, Ct);
        await ResponseContractCapture.WriteAsync(available, "helpdesk-limits-classifies", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);
        assistant.Availability = "paused";
        using var paused = await person.GetAsync(Limits, Ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (available.StatusCode, paused.StatusCode));
        var classifying = await available.ReadJsonAsync();
        var notClassifying = await paused.ReadJsonAsync();
        Assert.True(classifying.GetProperty("classifies").GetBoolean());
        Assert.False(notClassifying.TryGetProperty("classifies", out _));
        // The field is the only difference: the other limits do not depend on the AI.
        Assert.Equal(
            notClassifying.EnumerateObject().Select(property => (property.Name, property.Value.GetRawText())),
            classifying.EnumerateObject().Where(property => property.Name != "classifies").Select(property => (property.Name, property.Value.GetRawText())));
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
        // `classifies` goes only when the installation classifies (phase 5): a boolean that is not required.
        var limitsSchema = document.GetProperty("components").GetProperty("schemas").GetProperty("HelpdeskLimitsResponse");
        Assert.Equal("boolean", limitsSchema.GetProperty("properties").GetProperty("classifies").GetProperty("type").GetString());
        string?[] required = limitsSchema.TryGetProperty("required", out var names) ? [.. names.EnumerateArray().Select(name => name.GetString())] : [];
        Assert.DoesNotContain("classifies", required);
        var videos = paths.GetProperty(Videos).GetProperty("post").GetProperty("responses");
        Assert.Equal("#/components/schemas/HelpdeskVideoUploadGrantResponse", Schema(videos.GetProperty("200")));
        Assert.True(videos.TryGetProperty("409", out _));
        Assert.True(videos.TryGetProperty("429", out _));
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
        IReadOnlyList<byte[]>? files = null, string? videoKey = null)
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
        if (videoKey is not null) form.Add(new StringContent(videoKey), "videoKey");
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

    private async Task<(HttpClient Client, string Email)> AccountAsync(WebApplicationFactory<Program> api,
        IReadOnlyCollection<string> permissions, string? displayName)
    {
        var (client, email, _) = await AccountWithIdAsync(api, permissions, displayName);
        return (client, email);
    }

    // The account is created in the database of the shared factory, which the hosts made with WithWebHostBuilder also use.
    private async Task<(HttpClient Client, string Email, Guid UserId)> AccountWithIdAsync(WebApplicationFactory<Program> api,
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
        return (client, email, id);
    }

    private WebApplicationFactory<Program> WithFiles(MemoryBrandFiles files, SimulatedAssistant? assistant = null) => factory.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPrivateFileStore>();
            services.AddSingleton<IPrivateFileStore>(files);
            if (assistant is not null) HelpdeskTestModule.UseAssistant(services, assistant);
        }));

    private WebApplicationFactory<Program> WithGrantIssuer() => factory.WithWebHostBuilder(builder =>
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IPrivateFileUploadGrantIssuer>();
            services.AddSingleton<IPrivateFileUploadGrantIssuer>(new FakeUploadGrantIssuer());
        }));

    private sealed class FakeUploadGrantIssuer : IPrivateFileUploadGrantIssuer
    {
        public bool IsAvailable => true;

        public string? UploadOrigin => "https://storage.example.test";

        public Task<Uri> CreateUploadGrantAsync(string key, DateTime expiresAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new Uri($"https://storage.example.test/files-content/{key}?sv=2024-11-04&sp=c&sr=b&spr=https&se={Uri.EscapeDataString(expiresAtUtc.ToString("O"))}&sig=fake"));
    }

    private Task RemoveAsync(Guid requestId) => factory.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var request = await db.Set<HelpdeskRequest>().Include(x => x.Attachments).SingleAsync(x => x.Id == requestId, Ct);
        var ids = request.Attachments.Select(x => x.StoredFileId)
            .Concat(request.VideoFileId is { } videoId ? [videoId] : [])
            .ToArray();
        db.Remove(request);
        await db.SaveChangesAsync(Ct);
        db.RemoveRange(await db.Set<StoredFile>().Where(file => ids.Contains(file.Id)).ToListAsync(Ct));
    });
}
