using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Web;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;

/// <summary>
/// Un Jira Cloud simulado, sin red: el HttpMessageHandler primario del cliente real de Soporte. Atiende las llamadas de la
/// REST v3 (crear, buscar por etiqueta y por fecha de cambio, listar los adjuntos, adjuntar, y leer y crear comentarios) con
/// el Basic del soporte y guarda los tickets, con la categoría de su estado y sus comentarios. El soporte trabaja con
/// <see cref="AddIssue"/>, <see cref="SetStatus"/>, <see cref="AddComment"/>, <see cref="EditComment"/> y
/// <see cref="DeleteComment"/>, que cambian la fecha de cambio del ticket con el reloj de los tests; un comentario se pierde
/// al responder con <see cref="LoseNextCommentResponse"/>.
/// Varios hosts comparten la misma instancia, como comparten el sitio. Puede tardar en contestar (<see cref="Hold"/>, o
/// sólo en los adjuntos con <see cref="HoldAttachments"/>),
/// crear y responder 500 (<see cref="LoseNextCreateResponse"/>), tardar en que la búsqueda vea un ticket
/// (<see cref="SearchLag"/>, en el reloj de los tests), fallar siempre hasta que vuelve (<see cref="Down"/>), rechazar la
/// próxima alta (<see cref="RejectNextCreate"/>) y fallar la próxima subida de una captura (<see cref="FailNextUploadOf"/>).
/// Para la clasificación (fase 5), la pantalla de alta de cualquier tipo tiene «Componentes», con los de
/// <see cref="AddComponent"/>, y «Prioridad», con las de <see cref="AddPriority"/>: la metadata del alta los da por páginas de
/// hasta <see cref="FieldPageLimit"/> campos, con las prioridades sin descripción, que da <c>GET /rest/api/3/priority/{id}</c>;
/// el alta guarda el componente y la prioridad que trae, y con <see cref="RejectClassificationFields"/> los rechaza, como
/// cuando cambió la pantalla de alta.
/// </summary>
internal sealed partial class SimulatedJira(TimeProvider clock, string accountEmail, string apiToken) : HttpMessageHandler
{
    private readonly Lock gate = new();
    private readonly List<SimulatedJiraIssue> issues = [];
    private readonly List<(string Id, string Name, string Description)> projectComponents = [];
    private readonly List<(string Id, string Name, string Description)> schemePriorities = [];
    private int nextComponentId = 10100;
    private int nextPriorityId = 1;
    private readonly string expectedAuthorization =
        "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{accountEmail}:{apiToken}"));
    private TaskCompletionSource? held;
    private bool holdingAttachmentsOnly;
    private TaskCompletionSource arrived = NewSignal();
    private int lostCreates;
    private int lostComments;
    private int lostTransitions;
    private int transitions;
    private int nextCommentId = 10001;
    private HttpStatusCode? rejectedCreate;
    private string? failingUpload;
    private (string Prefix, HttpStatusCode Status)? lostUploadResponse;
    private int creates;
    private int uploads;
    private int searches;
    private int commentReads;
    private int received;
    private int commentCreates;
    private int nextNumber = 100;

    /// <summary>Lo que tarda la búsqueda en ver un ticket recién creado, en el reloj de los tests.</summary>
    public TimeSpan SearchLag { get; set; }

    /// <summary>Caído: cada llamada responde 503 sin hacer nada, hasta que vuelve.</summary>
    public bool Down { get; set; }

    /// <summary>
    /// Lo que tarda en contestar cada llamada, en tiempo real: el caché de Redis coordina sus esperas y sus leases con el reloj
    /// del sistema, no con el de los tests. La llamada cuenta al llegar.
    /// </summary>
    public TimeSpan ResponseDelay { get; set; }

    /// <summary>Cuántos campos devuelve como mucho cada página de la metadata del alta, aunque se pidan más (50, como Jira).</summary>
    public int FieldPageLimit { get; set; } = 50;

    /// <summary>
    /// La pantalla de alta perdió «Componentes» y «Prioridad» después de leer las opciones: un alta que trae alguno responde
    /// 400 con un error por cada uno y no crea nada, hasta que se apaga. El alta sin ellos sigue andando.
    /// </summary>
    public bool RejectClassificationFields { get; set; }

    /// <summary>Suma un componente al proyecto, con su descripción (vacía es sin descripción); devuelve su id.</summary>
    public string AddComponent(string name, string description = "")
    {
        lock (gate)
        {
            var id = (nextComponentId++).ToString(CultureInfo.InvariantCulture);
            projectComponents.Add((id, name, description));
            return id;
        }
    }

    /// <summary>Suma una prioridad al esquema del proyecto, con su descripción (vacía es sin descripción); devuelve su id.</summary>
    public string AddPriority(string name, string description = "")
    {
        lock (gate)
        {
            var id = (nextPriorityId++).ToString(CultureInfo.InvariantCulture);
            schemePriorities.Add((id, name, description));
            return id;
        }
    }

    /// <summary>El Basic del soporte (el correo y el token en base64), para buscarlo donde no debe estar.</summary>
    public string BasicCredentials => expectedAuthorization["Basic ".Length..];

    public int CreateCalls => Volatile.Read(ref creates);

    /// <summary>Todas las llamadas que llegaron, también las que se cortaron por <see cref="Down"/> o por el Basic.</summary>
    public int CallsReceived => Volatile.Read(ref received);

    public int SearchCalls => Volatile.Read(ref searches);

    /// <summary>Las lecturas de comentarios que llegaron (una por página), acumuladas: compará diferencias.</summary>
    public int CommentReads => Volatile.Read(ref commentReads);

    /// <summary>Los comentarios que se intentaron crear por la API, también el que perdió su respuesta.</summary>
    public int CommentCreates => Volatile.Read(ref commentCreates);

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

    /// <summary>
    /// Siembra un ticket con esas etiquetas, en la categoría <c>new</c> y con la fecha de cambio de ahora: el de un pedido
    /// sembrado. La clave es única entre los tickets.
    /// </summary>
    public SimulatedJiraIssue AddIssue(string key, params string[] labels)
    {
        var issue = new SimulatedJiraIssue(key, "10001", key, labels, "", clock.GetUtcNow());
        lock (gate)
        {
            if (issues.Any(existing => existing.Key == key)) throw new InvalidOperationException($"The ticket {key} already exists.");
            issues.Add(issue);
        }

        return issue;
    }

    /// <summary>Cambia la categoría del estado del ticket (<c>new</c>, <c>indeterminate</c> o <c>done</c>).</summary>
    public void SetStatus(string key, string categoryKey) => Required(key).SetCategory(categoryKey, clock.GetUtcNow());

    /// <summary>Borra el ticket del Jira simulado: desaparece de la búsqueda y su lectura responde 404.</summary>
    public void DeleteIssue(string key)
    {
        lock (gate)
        {
            if (issues.RemoveAll(existing => existing.Key == key) == 0)
            {
                throw new InvalidOperationException($"The ticket {key} does not exist.");
            }
        }
    }

    /// <summary>El soporte escribe un comentario; devuelve su id.</summary>
    public string AddComment(string key, string text)
    {
        string id;
        lock (gate) id = (nextCommentId++).ToString(CultureInfo.InvariantCulture);
        Required(key).AddComment(id, text, clock.GetUtcNow());
        return id;
    }

    public void EditComment(string key, string id, string text) => Required(key).EditComment(id, text, clock.GetUtcNow());

    public void DeleteComment(string key, string id) => Required(key).DeleteComment(id, clock.GetUtcNow());

    /// <summary>
    /// Sin «Transicionar incidencias» (fase 6): como Jira, no responde 403, sino la lista de transiciones vacía, y no hay con qué moverlo.
    /// </summary>
    public bool WithoutTransitionPermission { get; set; }

    /// <summary>Cuántas veces la API movió un ticket (<c>POST .../transitions</c> aceptado), acumulado.</summary>
    public int TransitionCalls => Volatile.Read(ref transitions);

    /// <summary>El próximo movimiento de un ticket se hace y la respuesta es un 500: la respuesta se pierde.</summary>
    public void LoseNextTransitionResponse()
    {
        lock (gate) lostTransitions++;
    }

    /// <summary>El próximo comentario que crea la API se guarda y la respuesta es un 500: la respuesta se pierde.</summary>
    public void LoseNextCommentResponse()
    {
        lock (gate) lostComments++;
    }

    private SimulatedJiraIssue Required(string key) => Find(key) ?? throw new InvalidOperationException($"The ticket {key} does not exist.");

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

    /// <summary>
    /// La próxima subida cuyo nombre empieza con <paramref name="fileNamePrefix"/> guarda el adjunto en el ticket y responde
    /// <paramref name="status"/> (por ejemplo, el 413 de Jira Cloud cuando igual se queda con el archivo).
    /// </summary>
    public void LoseNextUploadResponseOf(string fileNamePrefix, HttpStatusCode status = HttpStatusCode.RequestEntityTooLarge)
    {
        lock (gate) lostUploadResponse = (fileNamePrefix, status);
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var path = request.RequestUri?.AbsolutePath ?? "";
        Interlocked.Increment(ref received);
        Task? waiting;
        lock (gate)
        {
            waiting = holdingAttachmentsOnly && !IssuePath().IsMatch(path) ? null : held?.Task;
            if (waiting is not null) arrived.TrySetResult();
        }

        if (waiting is not null) await waiting.WaitAsync(cancellationToken);
        if (ResponseDelay > TimeSpan.Zero) await Task.Delay(ResponseDelay, TimeProvider.System, cancellationToken);
        if (!string.Equals(request.Headers.Authorization?.ToString(), expectedAuthorization, StringComparison.Ordinal))
        {
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        }

        if (Down) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);

        if (request.Method == HttpMethod.Post && path == "/rest/api/3/issue") return await CreateAsync(request, cancellationToken);
        if (request.Method == HttpMethod.Post && path == "/rest/api/3/search/jql") return await SearchAsync(request, cancellationToken);
        if (request.Method == HttpMethod.Get && CreationMetadataPath().IsMatch(path)) return ListCreationFields(request.RequestUri!.Query);
        if (request.Method == HttpMethod.Get && PriorityPath().Match(path) is { Success: true } priority) return GetPriority(priority.Groups[1].Value);
        if (CommentPath().Match(path) is { Success: true } commented)
        {
            if (request.Method == HttpMethod.Get) return ListComments(commented.Groups[1].Value, request.RequestUri!.Query);
            if (request.Method == HttpMethod.Post) return await CreateCommentAsync(commented.Groups[1].Value, request, cancellationToken);
        }

        if (TransitionPath().Match(path) is { Success: true } moved)
        {
            if (request.Method == HttpMethod.Get) return ListTransitions(moved.Groups[1].Value);
            if (request.Method == HttpMethod.Post) return await TransitionAsync(moved.Groups[1].Value, request, cancellationToken);
        }

        if (IssuePath().Match(path) is { Success: true } issue)
        {
            if (request.Method == HttpMethod.Get && request.RequestUri?.Query is "?fields=status" or "?fields=status,statuscategorychangedate")
            {
                return GetStatus(issue.Groups[1].Value);
            }

            if (request.Method == HttpMethod.Get && request.RequestUri?.Query == "?fields=attachment") return ListAttachments(issue.Groups[1].Value);
            if (request.Method == HttpMethod.Post && issue.Groups[2].Success) return await AttachAsync(issue.Groups[1].Value, request, cancellationToken);
        }

        return new HttpResponseMessage(HttpStatusCode.NotFound);
    }

    private async Task<HttpResponseMessage> CreateAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref creates);
        var fields = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!["fields"]!;
        string[] componentIds = fields["components"] is JsonArray components
            ? [.. components.Select(component => component!["id"]!.GetValue<string>())]
            : [];
        var priorityId = fields["priority"]?["id"]?.GetValue<string>();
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

            if (RejectClassificationFields && (componentIds.Length > 0 || priorityId is not null))
            {
                var errors = new JsonObject();
                if (componentIds.Length > 0) errors["components"] = "Field 'components' cannot be set. It is not on the appropriate screen, or unknown.";
                if (priorityId is not null) errors["priority"] = "Field 'priority' cannot be set. It is not on the appropriate screen, or unknown.";
                return Json(HttpStatusCode.BadRequest, new JsonObject { ["errorMessages"] = new JsonArray(), ["errors"] = errors });
            }

            issue = new SimulatedJiraIssue(
                fields["project"]!["key"]!.GetValue<string>() + "-" + (nextNumber++).ToString(CultureInfo.InvariantCulture),
                fields["issuetype"]!["id"]!.GetValue<string>(),
                fields["summary"]!.GetValue<string>(),
                [.. fields["labels"]!.AsArray().Select(label => label!.GetValue<string>())],
                TextOf(fields["description"]!),
                clock.GetUtcNow(),
                componentIds,
                priorityId);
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
        if (UpdatedClause().Match(jql) is { Success: true } window)
        {
            var since = now - TimeSpan.FromMinutes(int.Parse(window.Groups[1].Value, CultureInfo.InvariantCulture));
            found = found.Where(issue => issue.UpdatedAt >= since);
        }

        return Json(HttpStatusCode.OK, new JsonObject
        {
            ["issues"] = new JsonArray([.. found.Select(issue => (JsonNode)new JsonObject
            {
                ["key"] = issue.Key,
                ["fields"] = new JsonObject
                {
                    ["status"] = new JsonObject { ["statusCategory"] = new JsonObject { ["key"] = issue.CategoryKey } },
                    ["statuscategorychangedate"] = issue.CategoryChangedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'+0000'", CultureInfo.InvariantCulture),
                },
            })]),
            ["isLast"] = true,
        });
    }

    // A page of the fields of the creation screen of any type, from startAt and up to the limit of the page, as the creation
    // metadata gives them: the components with their description, only when there is one, and the priorities without it.
    private HttpResponseMessage ListCreationFields(string query)
    {
        var parameters = HttpUtility.ParseQueryString(query);
        var startAt = int.Parse(parameters["startAt"] ?? "0", CultureInfo.InvariantCulture);
        var maxResults = Math.Min(int.Parse(parameters["maxResults"] ?? "50", CultureInfo.InvariantCulture), FieldPageLimit);
        lock (gate)
        {
            JsonObject[] fields =
            [
                CreationField("issuetype", "Tipo de incidencia", required: true),
                CreationField("summary", "Resumen", required: true),
                CreationField("components", "Componentes", values: [.. projectComponents.Select(component =>
                {
                    var node = new JsonObject { ["id"] = component.Id, ["name"] = component.Name };
                    if (component.Description.Length > 0) node["description"] = component.Description;
                    return node;
                })]),
                CreationField("description", "Descripción"),
                CreationField("priority", "Prioridad", values: [.. schemePriorities.Select(priority => new JsonObject
                {
                    ["id"] = priority.Id,
                    ["name"] = priority.Name,
                    ["iconUrl"] = $"https://simulated.atlassian.net/images/icons/priorities/{priority.Id}.svg",
                })]),
                CreationField("labels", "Etiquetas"),
            ];
            var page = fields.Skip(startAt).Take(maxResults).ToArray();
            return Json(HttpStatusCode.OK, new JsonObject
            {
                ["startAt"] = startAt,
                ["maxResults"] = maxResults,
                ["total"] = fields.Length,
                ["fields"] = new JsonArray([.. page]),
            });
        }
    }

    // One priority of the scheme with its description, only when there is one; 404 if there is no such priority.
    private HttpResponseMessage GetPriority(string id)
    {
        lock (gate)
        {
            var index = schemePriorities.FindIndex(priority => priority.Id == id);
            if (index < 0) return new HttpResponseMessage(HttpStatusCode.NotFound);
            var (_, name, description) = schemePriorities[index];
            var node = new JsonObject { ["id"] = id, ["name"] = name, ["statusColor"] = "#ffd351" };
            if (description.Length > 0) node["description"] = description;
            return Json(HttpStatusCode.OK, node);
        }
    }

    private static JsonObject CreationField(string id, string name, bool required = false, JsonObject[]? values = null)
    {
        var field = new JsonObject { ["required"] = required, ["name"] = name, ["fieldId"] = id, ["key"] = id, ["operations"] = new JsonArray("set") };
        if (values is not null) field["allowedValues"] = new JsonArray([.. values]);
        return field;
    }

    private HttpResponseMessage GetStatus(string key)
    {
        if (Find(key) is not { } issue) return new HttpResponseMessage(HttpStatusCode.NotFound);
        return Json(HttpStatusCode.OK, new JsonObject
        {
            ["key"] = issue.Key,
            ["fields"] = new JsonObject
            {
                ["status"] = new JsonObject { ["statusCategory"] = new JsonObject { ["key"] = issue.CategoryKey } },
                ["statuscategorychangedate"] = issue.CategoryChangedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'+0000'", CultureInfo.InvariantCulture),
            },
        });
    }

    // The transitions of the support workflow from any status: one to «En curso» and two to «Por hacer», like a reopening and a backlog.
    private HttpResponseMessage ListTransitions(string key)
    {
        if (Find(key) is null) return new HttpResponseMessage(HttpStatusCode.NotFound);
        if (WithoutTransitionPermission) return Json(HttpStatusCode.OK, new JsonObject { ["transitions"] = new JsonArray() });
        return Json(HttpStatusCode.OK, new JsonObject
        {
            ["transitions"] = new JsonArray(
                Transition("31", "En curso", "indeterminate"),
                Transition("11", "Por hacer", "new"),
                Transition("41", "Backlog", "new")),
        });

        static JsonNode Transition(string id, string name, string category) => new JsonObject
        {
            ["id"] = id,
            ["name"] = name,
            ["to"] = new JsonObject { ["statusCategory"] = new JsonObject { ["key"] = category } },
        };
    }

    private async Task<HttpResponseMessage> TransitionAsync(string key, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Find(key) is not { } issue) return new HttpResponseMessage(HttpStatusCode.NotFound);
        var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
        var category = body?["transition"]?["id"]?.GetValue<string>() switch
        {
            "31" => "indeterminate",
            "11" or "41" => "new",
            _ => null,
        };
        if (category is null) return new HttpResponseMessage(HttpStatusCode.BadRequest);

        issue.SetCategory(category, clock.GetUtcNow());
        Interlocked.Increment(ref transitions);
        lock (gate)
        {
            if (lostTransitions > 0)
            {
                lostTransitions--;
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }
        }

        return new HttpResponseMessage(HttpStatusCode.NoContent);
    }

    private HttpResponseMessage ListComments(string key, string query)
    {
        Interlocked.Increment(ref commentReads);
        if (Find(key) is not { } issue) return new HttpResponseMessage(HttpStatusCode.NotFound);
        var parameters = HttpUtility.ParseQueryString(query);
        var startAt = int.Parse(parameters["startAt"] ?? "0", CultureInfo.InvariantCulture);
        var maxResults = int.Parse(parameters["maxResults"] ?? "50", CultureInfo.InvariantCulture);
        var all = issue.Comments;
        return Json(HttpStatusCode.OK, new JsonObject
        {
            ["startAt"] = startAt,
            ["maxResults"] = maxResults,
            ["total"] = all.Count,
            ["comments"] = new JsonArray([.. all.Skip(startAt).Take(maxResults).Select(comment => (JsonNode)new JsonObject
            {
                ["id"] = comment.Id,
                ["created"] = comment.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'+0000'", CultureInfo.InvariantCulture),
                ["body"] = Document(comment.Text),
            })]),
        });
    }

    private async Task<HttpResponseMessage> CreateCommentAsync(string key, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref commentCreates);
        if (Find(key) is not { } issue) return new HttpResponseMessage(HttpStatusCode.NotFound);
        var text = TextOf(JsonNode.Parse(await request.Content!.ReadAsStringAsync(cancellationToken))!["body"]!).TrimEnd('\n');
        string id;
        bool lose;
        lock (gate)
        {
            id = (nextCommentId++).ToString(CultureInfo.InvariantCulture);
            lose = lostComments > 0;
            if (lose) lostComments--;
        }

        issue.AddComment(id, text, clock.GetUtcNow());
        return lose
            ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
            : Json(HttpStatusCode.Created, new JsonObject { ["id"] = id });
    }

    // A comment as Jira returns it: one paragraph per line of text.
    private static JsonObject Document(string text) => new()
    {
        ["type"] = "doc",
        ["version"] = 1,
        ["content"] = new JsonArray([.. text.Split('\n').Select(line => (JsonNode)new JsonObject
        {
            ["type"] = "paragraph",
            ["content"] = line.Length == 0
                ? new JsonArray()
                : new JsonArray(new JsonObject { ["type"] = "text", ["text"] = line }),
        })]),
    };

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
            lock (gate)
            {
                if (lostUploadResponse is { } lost && name.StartsWith(lost.Prefix, StringComparison.Ordinal))
                {
                    lostUploadResponse = null;
                    return new HttpResponseMessage(lost.Status);
                }
            }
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

    [GeneratedRegex("^/rest/api/3/issue/([A-Z][A-Z0-9_]*-[0-9]+)/comment$")]
    private static partial Regex CommentPath();

    [GeneratedRegex("^/rest/api/3/issue/([A-Z][A-Z0-9_]*-[0-9]+)/transitions$")]
    private static partial Regex TransitionPath();

    [GeneratedRegex("^/rest/api/3/issue/createmeta/[A-Z][A-Z0-9_]*/issuetypes/[0-9]+$")]
    private static partial Regex CreationMetadataPath();

    [GeneratedRegex("^/rest/api/3/priority/([0-9]+)$")]
    private static partial Regex PriorityPath();

    [GeneratedRegex("labels = \"([^\"]+)\"")]
    private static partial Regex LabelClause();

    [GeneratedRegex("updated >= \"-([0-9]+)m\"")]
    private static partial Regex UpdatedClause();
}

/// <summary>
/// Un ticket del Jira simulado: lo que llegó al crearlo (también el componente y la prioridad), la categoría de su estado,
/// cuándo cambió por última vez, sus comentarios y sus adjuntos, con su contenido.
/// </summary>
internal sealed class SimulatedJiraIssue(string key, string issueTypeId, string summary, IReadOnlyList<string> labels, string description,
    DateTimeOffset createdAt, IReadOnlyList<string>? componentIds = null, string? priorityId = null)
{
    /// <summary>Los ids de los componentes con que se creó; vacío si llegó sin clasificar.</summary>
    public IReadOnlyList<string> ComponentIds { get; } = componentIds ?? [];

    /// <summary>El id de la prioridad con que se creó; null si llegó sin ella (Jira pone la del esquema por omisión).</summary>
    public string? PriorityId { get; } = priorityId;

    private readonly List<(string Name, byte[] Content)> attachments = [];
    private readonly List<SimulatedJiraComment> comments = [];
    private string categoryKey = "new";
    private DateTimeOffset categoryChangedAt = createdAt;
    private DateTimeOffset updatedAt = createdAt;

    public string Key { get; } = key;
    public string IssueTypeId { get; } = issueTypeId;
    public string Summary { get; } = summary;
    public IReadOnlyList<string> Labels { get; } = labels;
    public string Description { get; } = description;
    public DateTimeOffset CreatedAt { get; } = createdAt;

    /// <summary>La categoría del estado: <c>new</c> por omisión.</summary>
    public string CategoryKey
    {
        get
        {
            lock (comments) return categoryKey;
        }
    }

    /// <summary>Cuándo cambió la categoría del estado (<c>statuscategorychangedate</c> de Jira).</summary>
    public DateTimeOffset CategoryChangedAt
    {
        get
        {
            lock (comments) return categoryChangedAt;
        }
    }

    /// <summary>Cuándo cambió por última vez: al crearlo, al cambiar su estado y al escribir, editar o borrar un comentario.</summary>
    public DateTimeOffset UpdatedAt
    {
        get
        {
            lock (comments) return updatedAt;
        }
    }

    /// <summary>Los comentarios, en el orden en que se escribieron.</summary>
    public IReadOnlyList<SimulatedJiraComment> Comments
    {
        get
        {
            lock (comments) return [.. comments];
        }
    }

    public void SetCategory(string category, DateTimeOffset at)
    {
        lock (comments)
        {
            if (categoryKey != category) categoryChangedAt = at;
            categoryKey = category;
            updatedAt = at;
        }
    }

    public void AddComment(string id, string text, DateTimeOffset at)
    {
        lock (comments)
        {
            comments.Add(new SimulatedJiraComment(id, text, at));
            updatedAt = at;
        }
    }

    public void EditComment(string id, string text, DateTimeOffset at)
    {
        lock (comments)
        {
            var index = comments.FindIndex(comment => comment.Id == id);
            if (index < 0) throw new InvalidOperationException($"The comment {id} does not exist.");
            comments[index] = comments[index] with { Text = text };
            updatedAt = at;
        }
    }

    public void DeleteComment(string id, DateTimeOffset at)
    {
        lock (comments)
        {
            if (comments.RemoveAll(comment => comment.Id == id) == 0) throw new InvalidOperationException($"The comment {id} does not exist.");
            updatedAt = at;
        }
    }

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

/// <summary>Un comentario del Jira simulado: su id, su texto (una línea por párrafo) y cuándo se escribió.</summary>
internal sealed record SimulatedJiraComment(string Id, string Text, DateTimeOffset CreatedAt);
