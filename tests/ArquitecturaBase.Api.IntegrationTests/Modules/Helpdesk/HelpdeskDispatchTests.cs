using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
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
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// El envío a Jira de punta a punta, con hosts de la Api sobre la misma base y un <see cref="SimulatedJira"/> compartido: dos
/// hosts sobre el mismo pedido, la respuesta perdida y la búsqueda que todavía no ve el ticket dejan un solo ticket, con su
/// tipo, sus etiquetas, el encabezado y cada captura una vez; una captura que falla al subir conserva la clave y el reintento
/// sube sólo la que falta; un rechazo de Jira cuenta un intento y el siguiente deja un solo ticket; el alta responde «Recibido» si Jira contesta dentro de la espera
/// y «Enviando» si tarda, y el worker lo completa; después de los intentos queda «No se pudo enviar» con <c>/health</c> en
/// Degraded, y vuelve cuando vuelve Jira. El token no sale en los logs ni en las respuestas, incluidas la del alta y una de error. El reloj es el de la factory: los
/// tests lo mueven para vencer las esperas y el caché de la readiness. Cada test borra lo suyo.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskDispatchTests(ApiFactory factory)
{
    private const string Requests = "/api/helpdesk/requests";
    private const string Problem = "problem";
    private const string LastTraceId = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];
    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 4, 5, 6];
    private static readonly TimeSpan HealthCacheWindow = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_hosts_on_the_same_request_leave_a_single_ticket()
    {
        var jira = NewJira();
        await using var first = Host(jira);
        await using var second = Host(jira);
        var (client, _) = await AccountAsync(first, "Dos Hosts");
        using var person = client;
        var requestId = await CreateSendingAsync(person, Title("dos hosts"));
        try
        {
            jira.Hold();
            var rounds = new[] { first, second }.Select(host => Task.Run(() => Worker(host).ProcessDueAsync(Ct), Ct)).ToArray();
            await jira.Arrived.WaitAsync(Patience, Ct);

            // The one holding the reservation waits for Jira; the other one finds nothing to do and ends.
            var loser = await Task.WhenAny(rounds).WaitAsync(Patience, Ct);
            await loser;
            Assert.Empty(jira.Issues);
            jira.Release();
            await Task.WhenAll(rounds).WaitAsync(Patience, Ct);

            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId)));
            Assert.Equal(1, jira.CreateCalls);
            Assert.Equal((HelpdeskRequestState.Received, ticket.Key), await StateAsync(requestId));
        }
        finally
        {
            jira.Release();
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task A_lost_response_and_a_search_that_does_not_see_the_ticket_yet_leave_one_ticket_with_its_header_and_each_screenshot_once()
    {
        var jira = NewJira();
        jira.SearchLag = TimeSpan.FromSeconds(50);
        var files = new MemoryBrandFiles();
        await using var first = Host(jira, files);
        await using var second = Host(jira, files);
        var (client, email) = await AccountAsync(first, "Ana Pruebas");
        using var person = client;
        var title = Title("respuesta perdida");
        var requestId = await CreateSendingAsync(person, title, [Png, Jpeg]);
        try
        {
            jira.LoseNextCreateResponse();
            await Worker(first).ProcessDueAsync(Ct);
            Assert.Equal((1, 0), (jira.CreateCalls, jira.SearchCalls));
            Assert.Equal((HelpdeskRequestState.Sending, (string?)null), await StateAsync(requestId));

            // Halfway through the search wait the search would not see the ticket yet, but nobody tries: it is not due.
            factory.Clock.Advance(TimeSpan.FromSeconds(30));
            await Task.WhenAll(Worker(first).ProcessDueAsync(Ct), Worker(second).ProcessDueAsync(Ct));
            Assert.Equal((1, 0), (jira.CreateCalls, jira.SearchCalls));

            // Past the wait, one host searches, finds it and uploads the screenshots; neither creates another one.
            factory.Clock.Advance(TimeSpan.FromSeconds(31));
            await Task.WhenAll(Worker(first).ProcessDueAsync(Ct), Worker(second).ProcessDueAsync(Ct));

            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId)));
            Assert.Equal((1, 1), (jira.CreateCalls, jira.SearchCalls));
            Assert.Equal((HelpdeskRequestState.Received, ticket.Key), await StateAsync(requestId));
            var saved = await SavedAsync(requestId);
            Assert.Equal("10001", ticket.IssueTypeId);
            Assert.Equal(title, ticket.Summary);
            Assert.Equal(["cliente-pruebas", RequestLabel(requestId)], ticket.Labels);
            Assert.Contains($"Pidió: Ana Pruebas ({email})", ticket.Description, StringComparison.Ordinal);
            Assert.Contains("Pantalla: Formularios (/forms/123)", ticket.Description, StringComparison.Ordinal);
            Assert.Contains($"Versión: {saved.Request.AppVersion}", ticket.Description, StringComparison.Ordinal);
            Assert.Contains($"Último error: {LastTraceId}", ticket.Description, StringComparison.Ordinal);
            Assert.Contains("Al tocar Guardar no pasa nada.", ticket.Description, StringComparison.Ordinal);
            Assert.Equal([$"captura-1-{saved.FileIds[0]:D}.png", $"captura-2-{saved.FileIds[1]:D}.jpg"], ticket.AttachmentNames);
            Assert.Equal([Png, Jpeg], ticket.Attachments.Select(attachment => attachment.Content));
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task A_screenshot_that_fails_to_upload_keeps_the_key_and_the_retry_uploads_only_the_missing_one()
    {
        var jira = NewJira();
        var files = new MemoryBrandFiles();
        await using var first = Host(jira, files);
        await using var second = Host(jira, files);
        var (client, _) = await AccountAsync(first, "Captura Pendiente");
        using var person = client;
        var requestId = await CreateSendingAsync(person, Title("captura a medio subir"), [Png, Jpeg]);
        try
        {
            jira.FailNextUploadOf("captura-2-");
            await Worker(first).ProcessDueAsync(Ct);

            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId)));
            var halfway = await SavedAsync(requestId);
            Assert.Equal((HelpdeskRequestState.Sending, ticket.Key, 1, false),
                (halfway.Request.State, halfway.Request.TicketKey, halfway.Request.Attempts, halfway.Request.LastAttemptUncertain));
            Assert.Equal([$"captura-1-{halfway.FileIds[0]:D}.png"], ticket.AttachmentNames);

            // The other host takes the retry: it lists the ticket, finds the first one and uploads only the second one.
            factory.Clock.Advance(HelpdeskRequest.FirstRetryDelay);
            await Worker(second).ProcessDueAsync(Ct);

            Assert.Equal((HelpdeskRequestState.Received, ticket.Key), await StateAsync(requestId));
            Assert.Equal([$"captura-1-{halfway.FileIds[0]:D}.png", $"captura-2-{halfway.FileIds[1]:D}.jpg"], ticket.AttachmentNames);
            Assert.Equal([Png, Jpeg], ticket.Attachments.Select(attachment => attachment.Content));
            Assert.Equal((1, 0, 3), (jira.CreateCalls, jira.SearchCalls, jira.UploadCalls));
            Assert.Single(jira.IssuesLabeled(RequestLabel(requestId)));
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task A_video_uploads_after_the_screenshots_and_a_413_that_kept_it_across_two_hosts_leaves_a_single_video()
    {
        byte[] mp4 = [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p', (byte)'m', (byte)'p', (byte)'4', (byte)'2', 7, 8, 9];
        var jira = NewJira();
        var files = new MemoryBrandFiles();
        await using var first = Host(jira, files);
        await using var second = Host(jira, files);
        var (client, _, userId) = await AccountWithIdAsync(first, "Video En Dos Hosts");
        using var person = client;

        var videoKey = HelpdeskRequest.VideoKeyFor(userId, Guid.CreateVersion7());
        await using (var videoStream = new MemoryStream(mp4))
            await files.WriteOnceAsync(videoKey, videoStream, "application/octet-stream", Ct);

        var requestId = await CreateSendingAsync(person, Title("video y 413"), [Png, Jpeg], videoKey: videoKey);
        try
        {
            jira.LoseNextUploadResponseOf("video-", HttpStatusCode.RequestEntityTooLarge);
            await Task.WhenAll(Worker(first).ProcessDueAsync(Ct), Worker(second).ProcessDueAsync(Ct));

            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId)));
            var halfway = await SavedAsync(requestId);
            Assert.NotNull(halfway.Request.VideoFileId);
            Assert.Equal((HelpdeskRequestState.Sending, ticket.Key, 1),
                (halfway.Request.State, halfway.Request.TicketKey, halfway.Request.Attempts));
            Assert.Equal(
                [$"captura-1-{halfway.FileIds[0]:D}.png", $"captura-2-{halfway.FileIds[1]:D}.jpg", $"video-{halfway.Request.VideoFileId:D}.mp4"],
                ticket.AttachmentNames);

            // On retry, two hosts run concurrently; one lists the ticket, sees the video already in Jira, uploads nothing more and marks Received.
            factory.Clock.Advance(HelpdeskRequest.FirstRetryDelay);
            await Task.WhenAll(Worker(first).ProcessDueAsync(Ct), Worker(second).ProcessDueAsync(Ct));

            Assert.Equal((HelpdeskRequestState.Received, ticket.Key), await StateAsync(requestId));
            Assert.Equal(
                [$"captura-1-{halfway.FileIds[0]:D}.png", $"captura-2-{halfway.FileIds[1]:D}.jpg", $"video-{halfway.Request.VideoFileId:D}.mp4"],
                ticket.AttachmentNames);
            Assert.Equal([Png, Jpeg, mp4], ticket.Attachments.Select(attachment => attachment.Content));
            Assert.Equal((1, 0, 3), (jira.CreateCalls, jira.SearchCalls, jira.UploadCalls));
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task A_rejection_from_jira_counts_one_attempt_and_the_next_one_leaves_a_single_ticket()
    {
        var jira = NewJira();
        await using var host = Host(jira);
        var (client, _) = await AccountAsync(host, "Alta Rechazada");
        using var person = client;
        var requestId = await CreateSendingAsync(person, Title("rechazo"));
        try
        {
            jira.RejectNextCreate(HttpStatusCode.BadRequest);
            await Worker(host).ProcessDueAsync(Ct);

            Assert.Empty(jira.IssuesLabeled(RequestLabel(requestId)));
            var rejected = (await SavedAsync(requestId)).Request;
            Assert.Equal((HelpdeskRequestState.Sending, (string?)null, 1, false),
                (rejected.State, rejected.TicketKey, rejected.Attempts, rejected.LastAttemptUncertain));

            // A rejection is certain: the retry creates again without searching first.
            factory.Clock.Advance(HelpdeskRequest.FirstRetryDelay);
            await Worker(host).ProcessDueAsync(Ct);

            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId)));
            Assert.Equal((HelpdeskRequestState.Received, ticket.Key), await StateAsync(requestId));
            Assert.Equal((2, 0), (jira.CreateCalls, jira.SearchCalls));
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task When_jira_answers_within_the_wait_the_creation_answers_received_with_its_key()
    {
        var jira = NewJira();
        await using var host = Host(jira, background: true);
        var (client, _) = await AccountAsync(host, "Dentro De La Espera");
        using var person = client;
        var title = Title("a tiempo");
        Guid? requestId = null;
        try
        {
            jira.Hold();
            var sending = person.PostAsync(Requests, Form(title), Ct);
            // The worker woke up with the notice and is waiting for Jira, while the creation waits on the stopped clock.
            await jira.Arrived.WaitAsync(Patience, Ct);
            jira.Release();
            requestId = await RequestOfAsync(jira, title);
            await UntilAsync(async () => (await StateAsync(requestId.Value)).State == HelpdeskRequestState.Received);

            using var response = await WhileTheClockRunsAsync(sending, TimeSpan.FromMilliseconds(500));

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var body = await response.ReadJsonAsync();
            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId.Value)));
            Assert.Equal((requestId.Value, ticket.Key, "received"),
                (body.GetProperty("id").GetGuid(), body.GetProperty("ticketKey").GetString(), body.GetProperty("state").GetString()));
        }
        finally
        {
            jira.Release();
            if (requestId is { } id) await RemoveAsync(id);
        }
    }

    [Fact]
    public async Task With_its_key_saved_and_its_screenshots_still_uploading_the_creation_keeps_waiting_and_answers_received()
    {
        var jira = NewJira();
        await using var host = Host(jira, new MemoryBrandFiles(), background: true);
        var (client, _) = await AccountAsync(host, "Capturas En La Espera");
        using var person = client;
        var title = Title("capturas en la espera");
        var poll = TimeSpan.FromMilliseconds(500);
        Guid? requestId = null;
        try
        {
            jira.HoldAttachments();
            var sending = person.PostAsync(Requests, Form(title, [Png, Jpeg]), Ct);
            // Jira created the ticket and the worker saved its key; the screenshots wait in Jira.
            await jira.Arrived.WaitAsync(Patience, Ct);
            requestId = await RequestOfAsync(jira, title);
            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId.Value)));
            Assert.Equal((HelpdeskRequestState.Sending, ticket.Key), await StateAsync(requestId.Value));

            // Within its wait, the creation reads the row with the key and still «Enviando»: it does not answer yet.
            for (var round = 0; round < 6 && !sending.IsCompleted; round++)
            {
                factory.Clock.Advance(poll);
                await Task.Delay(200, Ct);
            }

            Assert.False(sending.IsCompleted, "The creation answered before the screenshots reached Jira.");

            jira.Release();
            await UntilAsync(async () => (await StateAsync(requestId.Value)).State == HelpdeskRequestState.Received);
            using var response = await WhileTheClockRunsAsync(sending, poll);

            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var body = await response.ReadJsonAsync();
            Assert.Equal((requestId.Value, ticket.Key, "received"),
                (body.GetProperty("id").GetGuid(), body.GetProperty("ticketKey").GetString(), body.GetProperty("state").GetString()));
            Assert.Equal([Png, Jpeg], ticket.Attachments.Select(attachment => attachment.Content));
        }
        finally
        {
            jira.Release();
            if (requestId is { } id) await RemoveAsync(id);
        }
    }

    [Fact]
    public async Task When_jira_is_slow_the_creation_answers_sending_and_the_worker_completes_it_without_another_request()
    {
        var jira = NewJira();
        await using var host = Host(jira, background: true);
        var (client, _) = await AccountAsync(host, "Jira Lento");
        using var person = client;
        Guid? requestId = null;
        try
        {
            jira.Hold();
            var sending = person.PostAsync(Requests, Form(Title("lento")), Ct);
            await jira.Arrived.WaitAsync(Patience, Ct);

            using var response = await WhileTheClockRunsAsync(sending, TimeSpan.FromSeconds(1));
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var body = await response.ReadJsonAsync();
            requestId = body.GetProperty("id").GetGuid();
            Assert.Equal((JsonValueKind.Null, "sending"), (body.GetProperty("ticketKey").ValueKind, body.GetProperty("state").GetString()));

            jira.Release();
            JsonElement row = default;
            await UntilAsync(async () => (row = await ListedAsync(person, requestId.Value)).GetProperty("state").GetString() == "received");

            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId.Value)));
            Assert.Equal(ticket.Key, row.GetProperty("ticketKey").GetString());
            Assert.Equal(1, jira.CreateCalls);
        }
        finally
        {
            jira.Release();
            if (requestId is { } id) await RemoveAsync(id);
        }
    }

    [Fact]
    public async Task After_its_attempts_a_request_is_failed_with_health_degraded_and_both_recover_when_jira_comes_back()
    {
        var jira = NewJira();
        var logs = new HelpdeskLogCapture();
        await using var first = Host(jira, logs: logs);
        await using var second = Host(jira, logs: logs);
        var (client, _) = await AccountAsync(first, "Jira Caido");
        using var person = client;
        using var anonymous = second.CreateClient();
        var answers = new List<string>();
        var requestId = await CreateSendingAsync(person, Title("caído"), answers: answers);
        try
        {
            answers.Add(await ProblemAsync(person));
            jira.Down = true;
            for (var attempt = 1; attempt <= HelpdeskRequest.FailedFromAttempt; attempt++)
            {
                factory.Clock.Advance(HelpdeskRequest.MaxRetryDelay);
                await Worker(attempt % 2 == 0 ? second : first).ProcessDueAsync(Ct);
            }

            var failed = await ListedAsync(person, requestId, answers);
            Assert.Equal("failed", failed.GetProperty("state").GetString());
            Assert.Equal(("Degraded", "Degraded"), (await HealthAsync(anonymous, answers), await HealthAsync(person, answers)));
            Assert.Equal(HealthStatus.Degraded, await HelpdeskEntryAsync(second));

            jira.Down = false;
            factory.Clock.Advance(HelpdeskRequest.MaxRetryDelay);
            await Worker(second).ProcessDueAsync(Ct);

            var received = await ListedAsync(person, requestId, answers);
            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId)));
            Assert.Equal(("received", ticket.Key), (received.GetProperty("state").GetString(), received.GetProperty("ticketKey").GetString()));
            Assert.Equal("Healthy", await HealthAsync(anonymous, answers));
            Assert.Equal(HealthStatus.Healthy, await HelpdeskEntryAsync(first));

            Assert.NotEmpty(logs.Entries);
            foreach (var secret in new[] { HelpdeskTestModule.ApiToken, jira.BasicCredentials })
            {
                Assert.DoesNotContain(logs.Entries, entry => entry.Contains(secret, StringComparison.Ordinal));
                Assert.DoesNotContain(answers, answer => answer.Contains(secret, StringComparison.Ordinal));
            }
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    // On the clock of the factory, which the search lag is measured with.
    private SimulatedJira NewJira() => new(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);

    // A host of the Api over the database of the factory, with the shared Jira; the worker runs alone only when asked.
    private WebApplicationFactory<Program> Host(SimulatedJira jira, MemoryBrandFiles? files = null, bool background = false,
        HelpdeskLogCapture? logs = null) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("Helpdesk:Worker:ProcessInBackground", background ? "true" : "false")
        .ConfigureTestServices(services =>
        {
            HelpdeskTestModule.UseJira(services, jira);
            if (files is not null)
            {
                services.RemoveAll<IPrivateFileStore>();
                services.AddSingleton<IPrivateFileStore>(files);
            }

            if (logs is not null) services.AddSingleton<ILoggerProvider>(logs);
        }));

    private static HelpdeskDispatchBackgroundService Worker(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<HelpdeskDispatchBackgroundService>();

    private static string Title(string scenario) => $"Envío {scenario} {Guid.NewGuid():N}";

    private static string RequestLabel(Guid requestId) => $"pedido-{requestId:D}";

    // Without the worker running alone, the creation waits its 5 seconds on the clock and answers «Enviando».
    private async Task<Guid> CreateSendingAsync(HttpClient person, string title, IReadOnlyList<byte[]>? files = null,
        List<string>? answers = null, string? videoKey = null)
    {
        using var response = await WhileTheClockRunsAsync(person.PostAsync(Requests, Form(title, files, videoKey), Ct), TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(Ct);
        answers?.Add(text);
        using var body = JsonDocument.Parse(text);
        Assert.Equal("sending", body.RootElement.GetProperty("state").GetString());
        return body.RootElement.GetProperty("id").GetGuid();
    }

    // A creation without a title: a ProblemDetails answer, which is also searched for the token.
    private static async Task<string> ProblemAsync(HttpClient person)
    {
        using var response = await person.PostAsync(Requests, Form(""), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadAsStringAsync(Ct);
    }

    // The creation waits for the ticket key on the test clock: it moves while the request is in flight.
    private async Task<HttpResponseMessage> WhileTheClockRunsAsync(Task<HttpResponseMessage> sending, TimeSpan step)
    {
        for (var round = 0; round < 600 && !sending.IsCompleted; round++)
        {
            factory.Clock.Advance(step);
            await Task.Delay(50, Ct);
        }

        return await sending;
    }

    private static async Task UntilAsync(Func<Task<bool>> condition)
    {
        // Real time: the worker runs on its own while the test clock stands still.
        var started = TimeProvider.System.GetTimestamp();
        while (!await condition())
        {
            Assert.True(TimeProvider.System.GetElapsedTime(started) < Patience, "The worker did not get there in time.");
            await Task.Delay(50, Ct);
        }
    }

    private static async Task<Guid> RequestOfAsync(SimulatedJira jira, string title)
    {
        SimulatedJiraIssue? issue = null;
        await UntilAsync(() => Task.FromResult((issue = jira.Issues.SingleOrDefault(created => created.Summary == title)) is not null));
        return Guid.Parse(issue!.Labels.Single(label => label.StartsWith("pedido-", StringComparison.Ordinal))["pedido-".Length..]);
    }

    private static async Task<JsonElement> ListedAsync(HttpClient person, Guid requestId, List<string>? answers = null)
    {
        using var response = await person.GetAsync(Requests + "?pageSize=100", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(Ct);
        answers?.Add(text);
        using var document = JsonDocument.Parse(text);
        return document.RootElement.GetProperty("items").EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == requestId).Clone();
    }

    // The readiness is cached for two seconds on the clock: it moves past that before asking again.
    private async Task<string> HealthAsync(HttpClient client, List<string> answers)
    {
        factory.Clock.Advance(HealthCacheWindow);
        using var response = await client.GetAsync("/health", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync(Ct);
        answers.Add(text);
        return text;
    }

    private static async Task<HealthStatus> HelpdeskEntryAsync(WebApplicationFactory<Program> host)
    {
        var report = await host.Services.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(check => check.Name == HelpdeskHealthCheck.Name, Ct);
        return report.Entries[HelpdeskHealthCheck.Name].Status;
    }

    private Task<(HelpdeskRequestState State, string? TicketKey)> StateAsync(Guid requestId) => factory.ExecuteDbContextAsync(async db =>
    {
        var request = await db.Set<HelpdeskRequest>().AsNoTracking().SingleAsync(x => x.Id == requestId, Ct);
        return (request.State, request.TicketKey);
    });

    private Task<(HelpdeskRequest Request, Guid[] FileIds)> SavedAsync(Guid requestId) => factory.ExecuteDbContextAsync(async db =>
    {
        var request = await db.Set<HelpdeskRequest>().AsNoTracking().Include(x => x.Attachments).SingleAsync(x => x.Id == requestId, Ct);
        return (request, request.Attachments.OrderBy(x => x.Position).Select(x => x.StoredFileId).ToArray());
    });

    private static MultipartFormDataContent Form(string title, IReadOnlyList<byte[]>? files = null, string? videoKey = null)
    {
        var form = new MultipartFormDataContent
        {
            { new StringContent(Problem), "type" },
            { new StringContent(title), "title" },
            { new StringContent("Al tocar Guardar no pasa nada."), "description" },
            { new StringContent("Formularios"), "screenName" },
            { new StringContent("/forms/123"), "screenPath" },
            { new StringContent(LastTraceId), "lastTraceId" },
        };
        if (videoKey is not null) form.Add(new StringContent(videoKey), "videoKey");
        foreach (var (content, index) in (files ?? []).Select((content, index) => (content, index)))
        {
            var file = new ByteArrayContent(content);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(file, "files", $"captura-{index}.bin");
        }

        return form;
    }

    private async Task<(HttpClient Client, string Email)> AccountAsync(WebApplicationFactory<Program> api, string displayName)
    {
        var (client, email, _) = await AccountWithIdAsync(api, displayName);
        return (client, email);
    }

    // The account is created in the database of the shared factory, which the hosts made with WithWebHostBuilder also use.
    private async Task<(HttpClient Client, string Email, Guid UserId)> AccountWithIdAsync(WebApplicationFactory<Program> api, string displayName)
    {
        var email = TestEmails.Unique("helpdesk-dispatch");
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, [HelpdeskPermissions.Request], Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(email).Value, null, false, displayName, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, email, id);
    }

    private Task RemoveAsync(Guid requestId) => factory.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        if (await db.Set<HelpdeskRequest>().Include(x => x.Attachments).SingleOrDefaultAsync(x => x.Id == requestId, Ct) is not { } request) return;
        var ids = request.Attachments.Select(x => x.StoredFileId)
            .Concat(request.VideoFileId is { } videoId ? [videoId] : [])
            .ToArray();
        db.Remove(request);
        await db.SaveChangesAsync(Ct);
        db.RemoveRange(await db.Set<StoredFile>().Where(file => ids.Contains(file.Id)).ToListAsync(Ct));
    });
}
