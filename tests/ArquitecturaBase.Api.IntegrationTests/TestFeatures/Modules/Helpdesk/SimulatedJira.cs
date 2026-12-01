using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;

/// <summary>
/// Un Jira Cloud simulado, sin red: el HttpMessageHandler primario del cliente real de Soporte. Atiende las cuatro llamadas
/// de la REST v3 (crear, buscar por etiqueta, listar los adjuntos y adjuntar) con el Basic del soporte y guarda los tickets.
/// Varios hosts comparten la misma instancia, como comparten el sitio. Puede tardar en contestar (<see cref="Hold"/>, o
/// sólo en los adjuntos con <see cref="HoldAttachments"/>),
/// crear y responder 500 (<see cref="LoseNextCreateResponse"/>), tardar en que la búsqueda vea un ticket
/// (<see cref="SearchLag"/>, en el reloj de los tests), fallar siempre hasta que vuelve (<see cref="Down"/>), rechazar la
/// próxima alta (<see cref="RejectNextCreate"/>) y fallar la próxima subida de una captura (<see cref="FailNextUploadOf"/>).
/// </summary>
internal sealed partial class SimulatedJira(TimeProvider clock, string accountEmail, string apiToken) : HttpMessageHandler
{
    private readonly Lock gate = new();
    private readonly List<SimulatedJiraIssue> issues = [];
    private readonly string expectedAuthorization =
        "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{accountEmail}:{apiToken}"));
    private TaskCompletionSource? held;
    private bool holdingAttachmentsOnly;
    private TaskCompletionSource arrived = NewSignal();
    private int lostCreates;
    private HttpStatusCode? rejectedCreate;
    private string? failingUpload;
    private int creates;
    private int uploads;
    private int searches;
    private int nextNumber = 100;

    /// <summary>Lo que tarda la búsqueda en ver un ticket recién creado, en el reloj de los tests.</summary>
    public TimeSpan SearchLag { get; set; }

    /// <summary>Caído: cada llamada responde 503 sin hacer nada, hasta que vuelve.</summary>
    public bool Down { get; set; }

    /// <summary>El Basic del soporte (el correo y el token en base64), para buscarlo donde no debe estar.</summary>
    public string BasicCredentials => expectedAuthorization["Basic ".Length..];

    public int CreateCalls => Volatile.Read(ref creates);

    public int SearchCalls => Volatile.Read(ref searches);

    /// <summary>Las subidas de capturas que llegaron, también las que fallaron.</summary>
    public int UploadCalls => Volatile.Read(ref uploads);

    /// <summary>Todos los tickets, en el orden en que se crearon.</summary>
    public IReadOnlyList<SimulatedJiraIssue> Issues
    {
        get
        {
            lock (gate) return [.. issues];
        }
    }

    /// <summary>Los tickets con la etiqueta, en el orden en que se crearon.</summary>
    public IReadOnlyList<SimulatedJiraIssue> IssuesLabeled(string label)
    {
        lock (gate) return [.. issues.Where(issue => issue.Labels.Contains(label))];
    }

    /// <summary>Desde ahora cada llamada espera, sin contestar, hasta <see cref="Release"/>.</summary>
    public void Hold() => HoldCalls(attachmentsOnly: false);

    /// <summary>
    /// Desde ahora sólo las llamadas de adjuntos (listarlos y subirlos) esperan hasta <see cref="Release"/>: el alta contesta y
    /// el ticket queda con su clave, sin sus capturas.
    /// </summary>
    public void HoldAttachments() => HoldCalls(attachmentsOnly: true);

    private void HoldCalls(bool attachmentsOnly)
    {
        lock (gate)
        {
            held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            holdingAttachmentsOnly = attachmentsOnly;
            arrived = NewSignal();
        }
    }

    /// <summary>Termina cuando una llamada llegó y espera por <see cref="Hold"/>.</summary>
    public Task Arrived
    {
        get
        {
            lock (gate) return arrived.Task;
        }
    }

    public void Release()
    {
        TaskCompletionSource? releasing;
        lock (gate)
        {
            releasing = held;
            held = null;
        }

        releasing?.TrySetResult();
    }

    /// <summary>La próxima alta crea el ticket y responde 500: la respuesta se pierde.</summary>
    public void LoseNextCreateResponse()
    {
        lock (gate) lostCreates++;
    }

    /// <summary>La próxima alta no crea nada y responde <paramref name="status"/> con los errores de Jira: un rechazo.</summary>
    public void RejectNextCreate(HttpStatusCode status)
    {
        lock (gate) rejectedCreate = status;
    }

    /// <summary>
    /// La próxima subida de una captura cuyo nombre empieza con <paramref name="fileNamePrefix"/> no guarda nada y responde 503.
    /// </summary>
    public void FailNextUploadOf(string fileNamePrefix)
    {
        lock (gate) failingUpload = fileNamePrefix;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? "";
        Task? waiting;
        lock (gate)
        {
            waiting = holdingAttachmentsOnly && !IssuePath().IsMatch(path) ? null : held?.Task;
            if (waiting is not null) arrived.TrySetResult();
        }

        if (waiting is not null) await waiting.WaitAsync(cancellationToken);
        if (!string.Equals(request.Headers.Authorization?.ToString(), expectedAuthorization, StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        if (Down) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        if (request.Method == HttpMethod.Post && path == "/rest/api/3/issue") return await CreateAsync(request, cancellationToken);
        if (request.Method == HttpMethod.Post && path == "/rest/api/3/search/jql") return await SearchAsync(request, cancellationToken);
        if (IssuePath().Match(path) is { Success: true } issue)
        {
            if (request.Method == HttpMethod.Get && request.RequestUri?.Query == "?fields=attachment") return ListAttachments(issue.Groups[1].Value);
            if (request.Method == HttpMethod.Post && issue.Groups[2].Success) return await AttachAsync(issue.Groups[1].Value, request, cancellationToken);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private async Task<HttpResponseMessage> CreateAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref creates);
        var fields = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!["fields"]!;
        SimulatedJiraIssue issue;
        lock (gate)
        {
            if (rejectedCreate is { } rejection)
            {
                rejectedCreate = null;
                return Json(rejection, new JsonObject
                {
                    ["errorMessages"] = new JsonArray(),
                    ["errors"] = new JsonObject { ["issuetype"] = "Specify a valid issue type" },
                });
            }

            issue = new SimulatedJiraIssue(
                fields["project"]!["key"]!.GetValue<string>() + "-" + (nextNumber++).ToString(CultureInfo.InvariantCulture),
                fields["issuetype"]!["id"]!.GetValue<string>(),
                fields["summary"]!.GetValue<string>(),
                [.. fields["labels"]!.AsArray().Select(label => label!.GetValue<string>())],
                TextOf(fields["description"]!),
                clock.GetUtcNow());
            issues.Add(issue);
        }

        lock (gate)
        {
            if (lostCreates > 0)
            {
                lostCreates--;
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }
        }

        return Json(HttpStatusCode.Created, new JsonObject { ["id"] = "1" + issue.Key[^3..], ["key"] = issue.Key });
    }

    private async Task<HttpResponseMessage> SearchAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref searches);
        var jql = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!["jql"]!.GetValue<string>();
        var label = LabelClause().Match(jql).Groups[1].Value;
        var now = clock.GetUtcNow();
        var found = IssuesLabeled(label).Where(issue => issue.CreatedAt + SearchLag <= now);
        return Json(HttpStatusCode.OK, new JsonObject
        {
            ["issues"] = new JsonArray([.. found.Select(issue => (JsonNode)new JsonObject { ["key"] = issue.Key })]),
        });
    }

    private HttpResponseMessage ListAttachments(string key)
    {
        if (Find(key) is not { } issue) return new HttpResponseMessage(HttpStatusCode.NotFound);
        var names = issue.AttachmentNames;
        return Json(HttpStatusCode.OK, new JsonObject
        {
            ["fields"] = new JsonObject
            {
                ["attachment"] = new JsonArray([.. names.Select(name => (JsonNode)new JsonObject { ["filename"] = name })]),
            },
        });
    }

    private async Task<HttpResponseMessage> AttachAsync(string key, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Find(key) is not { } issue) return new HttpResponseMessage(HttpStatusCode.NotFound);
        if (!request.Headers.TryGetValues("X-Atlassian-Token", out var check) || !check.Contains("no-check"))
        {
            return new HttpResponseMessage(HttpStatusCode.Forbidden);
        }

        Interlocked.Increment(ref uploads);
        var form = (MultipartFormDataContent)request.Content!;
        foreach (var part in form)
        {
            var name = part.Headers.ContentDisposition?.FileNameStar ?? part.Headers.ContentDisposition?.FileName?.Trim('"') ?? "";
            lock (gate)
            {
                if (failingUpload is { } prefix && name.StartsWith(prefix, StringComparison.Ordinal))
                {
                    failingUpload = null;
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                }
            }

            issue.Attach(name, await part.ReadAsByteArrayAsync(cancellationToken));
        }

        return Json(HttpStatusCode.OK, new JsonArray());
    }

    private SimulatedJiraIssue? Find(string key)
    {
        lock (gate) return issues.SingleOrDefault(issue => issue.Key == key);
    }

    // The ADF document as plain text: each paragraph and each hard break on its own line, enough to read the header.
    private static string TextOf(JsonNode document)
    {
        var text = new StringBuilder();
        void Walk(JsonNode? node)
        {
            if (node is not JsonObject element) return;
            var type = element["type"]?.GetValue<string>();
            if (type == "hardBreak") text.Append('\n');
            if (element["text"] is { } value) text.Append(value.GetValue<string>());
            if (element["content"] is JsonArray children)
            {
                foreach (var child in children) Walk(child);
            }

            if (type is "paragraph" or "rule") text.Append('\n');
        }

        Walk(document);
        return text.ToString();
    }

    private static HttpResponseMessage Json(HttpStatusCode status, JsonNode body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [GeneratedRegex("^/rest/api/3/issue/([A-Z][A-Z0-9_]*-[0-9]+)(/attachments)?$")]
    private static partial Regex IssuePath();

    [GeneratedRegex("labels = \"([^\"]+)\"")]
    private static partial Regex LabelClause();
}

/// <summary>Un ticket del Jira simulado: lo que llegó al crearlo y sus adjuntos, con su contenido.</summary>
internal sealed class SimulatedJiraIssue(string key, string issueTypeId, string summary, IReadOnlyList<string> labels, string description,
    DateTimeOffset createdAt)
{
    private readonly List<(string Name, byte[] Content)> attachments = [];

    public string Key { get; } = key;
    public string IssueTypeId { get; } = issueTypeId;
    public string Summary { get; } = summary;
    public IReadOnlyList<string> Labels { get; } = labels;
    public string Description { get; } = description;
    public DateTimeOffset CreatedAt { get; } = createdAt;

    public IReadOnlyList<(string Name, byte[] Content)> Attachments
    {
        get
        {
            lock (attachments) return [.. attachments];
        }
    }

    public IReadOnlyList<string> AttachmentNames => [.. Attachments.Select(attachment => attachment.Name)];

    public void Attach(string name, byte[] content)
    {
        lock (attachments) attachments.Add((name, content));
    }
}
