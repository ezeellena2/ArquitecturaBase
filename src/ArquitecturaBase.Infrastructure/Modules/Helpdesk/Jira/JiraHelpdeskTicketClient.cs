using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Jira;

/// <summary>
/// El cliente de la API REST v3 de Jira Cloud del soporte, con Basic (el correo y el token de la cuenta del soporte):
/// <c>POST /rest/api/3/issue</c>, <c>POST /rest/api/3/search/jql</c>, <c>GET /rest/api/3/issue/{key}?fields=attachment</c>
/// y <c>POST /rest/api/3/issue/{key}/attachments</c>; en la fase 2, la misma búsqueda por la etiqueta de la instalación y
/// la fecha de cambio, y <c>GET</c> y <c>POST /rest/api/3/issue/{key}/comment</c>, por páginas de <see cref="PageSize"/>;
/// en la fase 5, <c>GET /rest/api/3/issue/createmeta/{key}/issuetypes/{id}</c> (la metadata del alta del tipo del pedido,
/// por páginas de campos) y <c>GET /rest/api/3/priority/{id}</c> de cada prioridad, para las opciones de la clasificación,
/// con sólo los alcances <c>read:jira-work</c> y <c>write:jira-work</c> del token; en la fase 6,
/// <c>GET</c> y <c>POST /rest/api/3/issue/{key}/transitions</c>, para volver a «Por hacer» un ticket «Listo».
/// Cada llamada va una vez y espera hasta <see cref="RequestTimeout"/>:
/// su HttpClient no tiene loggers, resiliencia ni redirecciones, porque los reintentos son del worker del envío. 2xx es
/// éxito; 408, 429, 5xx, timeout y fallas de red, incierto; el resto, rechazo. Ni los resultados ni las excepciones llevan
/// el token ni el cuerpo de la respuesta.
/// </summary>
internal sealed class JiraHelpdeskTicketClient(HttpClient httpClient, IOptions<HelpdeskOptions> options, TimeProvider timeProvider,
    JiraClassificationOptionsCache? classificationCache = null)
    : IHelpdeskTicketClient
{
    /// <summary>Lo que espera cada llamada, incluida la subida de una captura de hasta 5 MiB.</summary>
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    /// <summary>Cuántos tickets, comentarios o campos de la pantalla de alta pide cada página.</summary>
    internal const int PageSize = 100;

    // The fields of the issue that carry the classification, as Jira names them in the errors of a refused creation.
    private const string ComponentsField = "components";
    private const string PriorityField = "priority";

    // The keys of the status categories, which do not change when the support renames or adds statuses.
    private const string DoneCategory = "done";
    private const string ToDoCategory = "new";

    public async Task<HelpdeskTicketCreateResult> CreateAsync(HelpdeskTicketDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var jira = Connection();
        var fields = new JsonObject
        {
            ["project"] = new JsonObject { ["key"] = jira.Options.ProjectKey },
            ["issuetype"] = new JsonObject { ["id"] = jira.IssueTypeOf(draft.Type) },
            ["summary"] = draft.Title,
            ["labels"] = new JsonArray([.. draft.Labels.Select(label => JsonValue.Create(label))]),
            ["description"] = JiraDocument.Of(draft),
        };

        // What the assistant chose goes in the fields of the issue; the reason is in the header of the description.
        var classificationFields = new List<string>(2);
        if (draft.Classification is HelpdeskTicketClassification.Classified classified)
        {
            if (classified.Component is { } component)
            {
                fields[ComponentsField] = new JsonArray(new JsonObject { ["id"] = component.Id });
                classificationFields.Add(ComponentsField);
            }

            if (classified.Priority is { } priority)
            {
                fields[PriorityField] = new JsonObject { ["id"] = priority.Id };
                classificationFields.Add(PriorityField);
            }
        }

        using var request = jira.Request(HttpMethod.Post, "rest/api/3/issue", Json(new JsonObject { ["fields"] = fields }));
        return await SendAsync(request, cancellationToken) switch
        {
            Reply.Success { Body: var json } when Read(json, root => root.GetProperty("key").GetString() ?? "") is { Length: > 0 } key =>
                new HelpdeskTicketCreateResult.Created(key),
            // The errors name only the fields of the classification it sent: the same issue without them can be created.
            Reply.Refused { StatusCode: 400, Body: var refusal } when classificationFields.Count > 0
                && Read(refusal, root => root.GetProperty("errors").EnumerateObject().Select(error => error.Name).ToArray()) is { Length: > 0 } named
                && named.All(classificationFields.Contains) => new HelpdeskTicketCreateResult.ClassificationRejected(),
            Reply.Refused { StatusCode: var status } => new HelpdeskTicketCreateResult.Rejected(status),
            _ => new HelpdeskTicketCreateResult.Uncertain(),
        };
    }

    public Task<HelpdeskClassificationOptionsResult> ListClassificationOptionsAsync(HelpdeskRequestType type, CancellationToken cancellationToken)
    {
        if (classificationCache is null) return LoadClassificationOptionsAsync(type, cancellationToken);

        var jira = Connection();
        return classificationCache.ListAsync(jira.Site, jira.Options.ProjectKey, jira.IssueTypeOf(type),
            jira.Options.AccountEmail, type, cancellationToken);
    }

    internal async Task<HelpdeskClassificationOptionsResult> LoadClassificationOptionsAsync(HelpdeskRequestType type, CancellationToken cancellationToken)
    {
        var jira = Connection();

        // What the creation of the type accepts, which the token of the support reads with read:jira-work: searching the
        // priorities, or reading their scheme, asks for a scope it does not have.
        var metadata = $"rest/api/3/issue/createmeta/{Uri.EscapeDataString(jira.Options.ProjectKey ?? "")}/issuetypes/"
            + Uri.EscapeDataString(jira.IssueTypeOf(type));
        IReadOnlyList<HelpdeskClassificationOption> components = [];
        IReadOnlyList<HelpdeskClassificationOption> listed = [];
        var read = 0;
        while (true)
        {
            var path = $"{metadata}?startAt={read.ToString(CultureInfo.InvariantCulture)}&maxResults={PageSize.ToString(CultureInfo.InvariantCulture)}";
            using var request = jira.Request(HttpMethod.Get, path, content: null);
            var reply = await SendAsync(request, cancellationToken);
            if (ValueOf(reply, CreationFieldsPage.Of) is not { } page) return OptionsFailure(reply);

            // A field that is not on the creation screen is not listed, and its list stays empty.
            components = page.Components ?? components;
            listed = page.Priorities ?? listed;
            read += page.Count;
            if (page.Count == 0 || read >= page.Total) break;
        }

        // The metadata lists the priorities without their description, which is what the assistant reads to choose (JT51).
        var priorities = new List<HelpdeskClassificationOption>(listed.Count);
        foreach (var priority in listed)
        {
            using var request = jira.Request(HttpMethod.Get, $"rest/api/3/priority/{Uri.EscapeDataString(priority.Id)}", content: null);
            var reply = await SendAsync(request, cancellationToken);
            if (ValueOf(reply, DescriptionOf) is not { } description) return OptionsFailure(reply);
            priorities.Add(priority with { Description = description });
        }

        return new HelpdeskClassificationOptionsResult.Listed(new HelpdeskClassificationOptions(components, priorities));
    }

    public async Task<HelpdeskTicketFindResult> FindByLabelAsync(string label, CancellationToken cancellationToken)
    {
        RequireLabel(label);
        var jira = Connection();
        var body = new JsonObject
        {
            ["jql"] = $"project = {jira.Options.ProjectKey} AND labels = \"{label}\"",
            ["fields"] = new JsonArray("key"),
            ["maxResults"] = 1,
        };

        using var request = jira.Request(HttpMethod.Post, "rest/api/3/search/jql", Json(body));
        var reply = await SendAsync(request, cancellationToken);
        var keys = reply is Reply.Success { Body: var json }
            ? Read(json, root => root.GetProperty("issues").EnumerateArray().Select(issue => issue.GetProperty("key").GetString()).ToArray())
            : null;
        return keys switch
        {
            [] => new HelpdeskTicketFindResult.NotFound(),
            [{ Length: > 0 } key, ..] => new HelpdeskTicketFindResult.Found(key),
            // A refused search cannot say there is no ticket: creating another one would duplicate it.
            _ => new HelpdeskTicketFindResult.Uncertain(),
        };
    }

    public async Task<HelpdeskTicketAttachmentsResult> ListAttachmentNamesAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var jira = Connection();

        using var request = jira.Request(HttpMethod.Get, $"rest/api/3/issue/{Uri.EscapeDataString(key)}?fields=attachment", content: null);
        var reply = await SendAsync(request, cancellationToken);
        var names = reply is Reply.Success { Body: var json }
            ? Read(json, root => root.GetProperty("fields").GetProperty("attachment").EnumerateArray()
                .Select(attachment => attachment.GetProperty("filename").GetString() ?? throw new JsonException()).ToArray())
            : null;
        return (reply, names) switch
        {
            (_, { } fileNames) => new HelpdeskTicketAttachmentsResult.Listed(fileNames),
            (Reply.Refused { StatusCode: var status }, _) => new HelpdeskTicketAttachmentsResult.Rejected(status),
            _ => new HelpdeskTicketAttachmentsResult.Uncertain(),
        };
    }

    public async Task<HelpdeskTicketAttachResult> AttachAsync(string key, string fileName, string contentType, Stream content,
        CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        ArgumentNullException.ThrowIfNull(content);
        var jira = Connection();

        var file = new StreamContent(content);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        var form = new MultipartFormDataContent { { file, "file", fileName } };
        using var request = jira.Request(HttpMethod.Post, $"rest/api/3/issue/{Uri.EscapeDataString(key)}/attachments", form);
        // Without it, Jira refuses the upload as a possible cross-site request.
        request.Headers.Add("X-Atlassian-Token", "no-check");
        return await SendAsync(request, cancellationToken, timeout) switch
        {
            Reply.Success => new HelpdeskTicketAttachResult.Attached(),
            Reply.Refused { StatusCode: var status } => new HelpdeskTicketAttachResult.Rejected(status),
            _ => new HelpdeskTicketAttachResult.Uncertain(),
        };
    }

    public async Task<HelpdeskTicketChangesResult> ListChangedAsync(string label, int? changedWithinMinutes, CancellationToken cancellationToken)
    {
        RequireLabel(label);
        if (changedWithinMinutes is <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(changedWithinMinutes), changedWithinMinutes, "The window is at least a minute.");
        }

        var jira = Connection();
        // Relative to Jira's clock: an absolute date would be read in the time zone of the support account.
        var jql = $"project = {jira.Options.ProjectKey} AND labels = \"{label}\""
            + (changedWithinMinutes is { } minutes ? $" AND updated >= \"-{minutes.ToString(CultureInfo.InvariantCulture)}m\"" : "");
        var tickets = new List<HelpdeskTicketChange>();
        string? pageToken = null;
        do
        {
            var body = new JsonObject
            {
                ["jql"] = jql,
                ["fields"] = new JsonArray("status", "statuscategorychangedate"),
                ["maxResults"] = PageSize,
            };
            if (pageToken is not null) body["nextPageToken"] = pageToken;
            using var request = jira.Request(HttpMethod.Post, "rest/api/3/search/jql", Json(body));
            var reply = await SendAsync(request, cancellationToken);
            if (reply is Reply.Refused { StatusCode: var status }) return new HelpdeskTicketChangesResult.Rejected(status);
            if ((reply is Reply.Success { Body: var json } ? Read(json, ChangesPage.Of) : null) is not { } page)
            {
                return new HelpdeskTicketChangesResult.Uncertain();
            }

            tickets.AddRange(page.Tickets);
            pageToken = page.NextPageToken;
        }
        while (pageToken is not null);

        return new HelpdeskTicketChangesResult.Listed(tickets);
    }

    public async Task<HelpdeskTicketPresenceResult> CheckTicketAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var jira = Connection();

        using var request = jira.Request(HttpMethod.Get,
            $"rest/api/3/issue/{Uri.EscapeDataString(key)}?fields=status,statuscategorychangedate", content: null);
        return await SendAsync(request, cancellationToken) switch
        {
            Reply.Success { Body: var json } when Read(json, root => StatusFields.Of(root.GetProperty("fields"))) is { } fields =>
                new HelpdeskTicketPresenceResult.Exists(fields.Status, fields.ChangedAtUtc),
            Reply.Refused { StatusCode: 404 } => new HelpdeskTicketPresenceResult.NotFound(),
            _ => new HelpdeskTicketPresenceResult.Unavailable(),
        };
    }

    public async Task<HelpdeskTicketReopenResult> ReopenAsync(string key, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var jira = Connection();
        var issue = $"rest/api/3/issue/{Uri.EscapeDataString(key)}";

        // The status first: a ticket that is no longer done is not moved, so a retry never reopens it twice.
        using var statusRequest = jira.Request(HttpMethod.Get, issue + "?fields=status", content: null);
        var statusReply = await SendAsync(statusRequest, cancellationToken);
        if (statusReply is not Reply.Success { Body: var statusJson }) return ReopenFailure(statusReply);
        var category = Read(statusJson, root =>
            root.GetProperty("fields").GetProperty("status").GetProperty("statusCategory").GetProperty("key").GetString() ?? "");
        if (category is not { Length: > 0 }) return new HelpdeskTicketReopenResult.Uncertain();
        if (category != DoneCategory) return new HelpdeskTicketReopenResult.AlreadyOpen();

        using var transitionsRequest = jira.Request(HttpMethod.Get, issue + "/transitions", content: null);
        var transitionsReply = await SendAsync(transitionsRequest, cancellationToken);
        if (transitionsReply is not Reply.Success { Body: var transitionsJson }) return ReopenFailure(transitionsReply);
        var transitionId = Read(transitionsJson, root => root.GetProperty("transitions").EnumerateArray()
            .Where(transition => transition.GetProperty("to").GetProperty("statusCategory").GetProperty("key").GetString() == ToDoCategory)
            .Select(transition => transition.GetProperty("id").GetString())
            .FirstOrDefault() ?? "");
        if (transitionId is null) return new HelpdeskTicketReopenResult.Uncertain();
        if (transitionId.Length == 0) return new HelpdeskTicketReopenResult.Rejected(null);

        using var moveRequest = jira.Request(HttpMethod.Post, issue + "/transitions",
            Json(new JsonObject { ["transition"] = new JsonObject { ["id"] = transitionId } }));
        return await SendAsync(moveRequest, cancellationToken) switch
        {
            Reply.Success => new HelpdeskTicketReopenResult.Reopened(),
            var failed => ReopenFailure(failed),
        };
    }

    public async Task<HelpdeskCustomerCommentsResult> ListCustomerCommentsAsync(string key, CancellationToken cancellationToken)
    {
        var (comments, refused) = await ReadCommentsAsync(key, cancellationToken);
        if (comments is null)
        {
            return refused is { } status ? new HelpdeskCustomerCommentsResult.Rejected(status) : new HelpdeskCustomerCommentsResult.Uncertain();
        }

        // Only the comments for the person leave the client: the rest never reach the database, the logs or the screen.
        var forCustomer = new List<HelpdeskSupportCommentContent>();
        foreach (var comment in comments)
        {
            if (HelpdeskSupportComment.TextForCustomer(comment.Text) is { } text)
            {
                forCustomer.Add(new HelpdeskSupportCommentContent(comment.Id, text, comment.CreatedAtUtc));
            }
        }

        return new HelpdeskCustomerCommentsResult.Listed(forCustomer);
    }

    public async Task<HelpdeskCommentFindResult> FindCommentAsync(string key, string marker, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(marker);
        var (comments, _) = await ReadCommentsAsync(key, cancellationToken);

        // A refused read cannot say the comment is not there: commenting again could duplicate it.
        if (comments is null) return new HelpdeskCommentFindResult.Uncertain();
        return comments.FirstOrDefault(comment => comment.Text.Contains(marker, StringComparison.Ordinal)) is { } found
            ? new HelpdeskCommentFindResult.Found(found.Id)
            : new HelpdeskCommentFindResult.NotFound();
    }

    public async Task<HelpdeskCommentCreateResult> CommentAsync(string key, HelpdeskCommentDraft draft, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(draft);
        var jira = Connection();

        using var request = jira.Request(HttpMethod.Post, $"rest/api/3/issue/{Uri.EscapeDataString(key)}/comment",
            Json(new JsonObject { ["body"] = JiraDocument.OfComment(draft) }));
        return await SendAsync(request, cancellationToken) switch
        {
            Reply.Success { Body: var json } when Read(json, root => root.GetProperty("id").GetString() ?? "") is { Length: > 0 } id =>
                new HelpdeskCommentCreateResult.Created(id),
            Reply.Refused { StatusCode: var status } => new HelpdeskCommentCreateResult.Rejected(status),
            _ => new HelpdeskCommentCreateResult.Uncertain(),
        };
    }

    // Every page of the ticket's comments with the text of each one. Without comments, the status when Jira refused, or
    // nothing when the answer was uncertain.
    private async Task<(IReadOnlyList<JiraComment>? Comments, int? RefusedStatus)> ReadCommentsAsync(string key,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var jira = Connection();
        var comments = new List<JiraComment>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        int? expectedTotal = null;
        while (true)
        {
            var path = $"rest/api/3/issue/{Uri.EscapeDataString(key)}/comment?startAt={comments.Count.ToString(CultureInfo.InvariantCulture)}"
                + $"&maxResults={PageSize.ToString(CultureInfo.InvariantCulture)}&orderBy=created";
            using var request = jira.Request(HttpMethod.Get, path, content: null);
            var reply = await SendAsync(request, cancellationToken);
            if (reply is Reply.Refused { StatusCode: var status }) return (null, status);
            if (ValueOf(reply, CommentsPage.Of) is not { } page) return (null, null);

            // Both replacing the history and ruling out a reply marker require every comment, including internal ones.
            expectedTotal ??= page.Total;
            if (page.StartAt != comments.Count || page.Total != expectedTotal || page.Comments.Count > page.Total - comments.Count)
            {
                return (null, null);
            }

            foreach (var comment in page.Comments)
            {
                if (!ids.Add(comment.Id)) return (null, null);
                comments.Add(comment);
            }

            if (comments.Count == page.Total) return (comments, null);
            if (page.Comments.Count == 0) return (null, null);
        }
    }

    private static void RequireLabel(string label)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (label.Any(character => character is '"' or '\\' || char.IsWhiteSpace(character)))
        {
            throw new ArgumentException("A Jira label has no quotes, backslashes or spaces.", nameof(label));
        }
    }

    // The category of the status, which does not change when the support renames or adds statuses. «No category» is to do.
    private static HelpdeskTicketStatus StatusOf(string? categoryKey) => categoryKey switch
    {
        "indeterminate" => HelpdeskTicketStatus.InProgress,
        DoneCategory => HelpdeskTicketStatus.Done,
        _ => HelpdeskTicketStatus.ToDo,
    };

    // Jira writes the offset without a colon (2026-12-02T10:12:33.123-0300), which the ISO parser does not take.
    private static DateTime JiraTime(string? value)
    {
        var text = value ?? throw new JsonException("A comment has no creation time.");
        if (text.Length > 5 && (text[^5] is '+' or '-') && text.AsSpan(text.Length - 4).IndexOfAnyExceptInRange('0', '9') < 0)
        {
            text = string.Concat(text.AsSpan(0, text.Length - 2), ":", text.AsSpan(text.Length - 2));
        }

        return DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed.UtcDateTime
            : throw new JsonException("A comment has a creation time that is not a date.");
    }

    private JiraConnection Connection()
    {
        var jira = options.Value.Jira;
        if (string.IsNullOrWhiteSpace(jira.BaseUrl) || !Uri.TryCreate(jira.BaseUrl.TrimEnd('/') + "/", UriKind.Absolute, out var site)
            || site.Scheme != Uri.UriSchemeHttps || string.IsNullOrWhiteSpace(jira.AccountEmail) || string.IsNullOrWhiteSpace(jira.ApiToken))
        {
            throw new InvalidOperationException("Helpdesk:Jira is not configured: with the module off, nobody calls Jira.");
        }

        return new JiraConnection(site, jira);
    }

    private async Task<Reply> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        using var deadline = new CancellationTokenSource(timeout ?? RequestTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token);
            var status = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                return new Reply.Success(await response.Content.ReadAsByteArrayAsync(linked.Token));
            }

            // The body of a refusal stays here: only the creation reads its errors, and no result carries it.
            return status is 408 or 429 or >= 500
                ? new Reply.Uncertain()
                : new Reply.Refused(status, await response.Content.ReadAsByteArrayAsync(linked.Token));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new Reply.Uncertain();
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            return new Reply.Uncertain();
        }
    }

    // A refusal (another 4xx) is certain; the rest may have moved the ticket. Without «Transicionar incidencias» Jira does not answer
    // 403: it lists no transitions, which is a refusal without a status (Rejected(null)), like a workflow with no way back to to do.
    private static HelpdeskTicketReopenResult ReopenFailure(Reply reply) => reply is Reply.Refused { StatusCode: var status }
        ? new HelpdeskTicketReopenResult.Rejected(status)
        : new HelpdeskTicketReopenResult.Uncertain();

    private static T? ValueOf<T>(Reply reply, Func<JsonElement, T> read)
        where T : class =>
        reply is Reply.Success { Body: var json } ? Read(json, read) : null;

    // Why the options are not read: another 4xx, or a success that cannot be read, is certain and asking again gives the same; 408,
    // 429, 5xx, a timeout or a network failure may pass.
    private static HelpdeskClassificationOptionsResult OptionsFailure(Reply reply) => reply switch
    {
        Reply.Refused { StatusCode: var status } => new HelpdeskClassificationOptionsResult.Refused(status),
        Reply.Success => new HelpdeskClassificationOptionsResult.Refused(null),
        _ => new HelpdeskClassificationOptionsResult.Unavailable(),
    };

    private static T? Read<T>(byte[] json, Func<JsonElement, T> read)
        where T : class
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return read(document.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return null;
        }
    }

    private static StringContent Json(JsonNode body) => new(body.ToJsonString(), Encoding.UTF8, "application/json");

    private sealed record JiraConnection(Uri Site, HelpdeskJiraOptions Options)
    {
        public HttpRequestMessage Request(HttpMethod method, string path, HttpContent? content)
        {
            var request = new HttpRequestMessage(method, new Uri(Site, path)) { Content = content };
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Options.AccountEmail}:{Options.ApiToken}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return request;
        }

        // The issue type of a request: its creation and the options of its classification use the same one.
        public string IssueTypeOf(HelpdeskRequestType type) =>
            (type == HelpdeskRequestType.Improvement ? Options.ImprovementIssueTypeId : Options.ProblemIssueTypeId) ?? "";

        public override string ToString() => $"JiraConnection {{ Site = {Site} }}";
    }

    // The category of the status of an issue and when it changed, as the search and the check of one ticket ask for them.
    private sealed record StatusFields(HelpdeskTicketStatus Status, DateTime? ChangedAtUtc)
    {
        public static StatusFields Of(JsonElement fields)
        {
            var changedAt = fields.TryGetProperty("statuscategorychangedate", out var rawChanged)
                && rawChanged.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(rawChanged.GetString())
                    ? JiraTime(rawChanged.GetString())
                    : (DateTime?)null;
            return new StatusFields(StatusOf(fields.GetProperty("status").GetProperty("statusCategory").GetProperty("key").GetString()), changedAt);
        }
    }

    private sealed record ChangesPage(IReadOnlyList<HelpdeskTicketChange> Tickets, string? NextPageToken)
    {
        public static ChangesPage Of(JsonElement root)
        {
            var tickets = root.GetProperty("issues").EnumerateArray().Select(issue =>
            {
                var status = StatusFields.Of(issue.GetProperty("fields"));
                return new HelpdeskTicketChange(
                    issue.GetProperty("key").GetString() is { Length: > 0 } key ? key : throw new JsonException("An issue has no key."),
                    status.Status,
                    status.ChangedAtUtc);
            }).ToArray();
            var last = root.TryGetProperty("isLast", out var isLast) && isLast.ValueKind == JsonValueKind.True;
            var token = root.TryGetProperty("nextPageToken", out var next) && next.ValueKind == JsonValueKind.String ? next.GetString() : null;
            return new ChangesPage(tickets, last ? null : token);
        }
    }

    private sealed record CommentsPage(IReadOnlyList<JiraComment> Comments, int StartAt, int Total)
    {
        public static CommentsPage Of(JsonElement root) => new(
            [.. root.GetProperty("comments").EnumerateArray().Select(comment => new JiraComment(
                comment.GetProperty("id").GetString() is { Length: > 0 } id ? id : throw new JsonException("A comment has no id."),
                comment.TryGetProperty("body", out var body) ? JiraDocument.TextOf(body) : "",
                JiraTime(comment.GetProperty("created").GetString())))],
            root.GetProperty("startAt").GetInt32(),
            root.GetProperty("total").GetInt32());
    }

    private sealed record JiraComment(string Id, string Text, DateTime CreatedAtUtc)
    {
        public override string ToString() => $"JiraComment {{ Id = {Id}, Text = [REDACTED] }}";
    }

    // A component or a priority as the assistant reads it: its id, its name and its description, empty without one. Without
    // an id or a name the answer cannot be read: the request would not take the option.
    private static HelpdeskClassificationOption OptionOf(JsonElement element) => new(
        RequiredText(element, "id"),
        RequiredText(element, "name"),
        DescriptionOf(element));

    // The description of a component or a priority, empty without one.
    private static string DescriptionOf(JsonElement element) =>
        element.TryGetProperty("description", out var description) && description.ValueKind == JsonValueKind.String ? description.GetString() ?? "" : "";

    private static string RequiredText(JsonElement element, string property) =>
        element.GetProperty(property).GetString() is { } value && !string.IsNullOrWhiteSpace(value)
            ? value
            : throw new JsonException($"An option has no {property}.");

    // A page of the fields of the creation screen of a type: how many it brings, how many the screen has, and the values that
    // «Componentes» and «Prioridad» take when they are on this page (null if not).
    private sealed record CreationFieldsPage(int Count, int Total, IReadOnlyList<HelpdeskClassificationOption>? Components,
        IReadOnlyList<HelpdeskClassificationOption>? Priorities)
    {
        public static CreationFieldsPage Of(JsonElement root)
        {
            var fields = root.GetProperty("fields").EnumerateArray().ToArray();
            return new CreationFieldsPage(fields.Length, root.GetProperty("total").GetInt32(), ValuesOf(fields, ComponentsField),
                ValuesOf(fields, PriorityField));
        }

        private static HelpdeskClassificationOption[]? ValuesOf(JsonElement[] fields, string fieldId) => fields
            .Where(field => field.GetProperty("fieldId").GetString() == fieldId)
            .Select(field => field.GetProperty("allowedValues").EnumerateArray().Select(OptionOf).ToArray())
            .FirstOrDefault();
    }

    private abstract record Reply
    {
        public sealed record Success(byte[] Body) : Reply;

        public sealed record Refused(int StatusCode, byte[] Body) : Reply;

        public sealed record Uncertain : Reply;
    }
}
