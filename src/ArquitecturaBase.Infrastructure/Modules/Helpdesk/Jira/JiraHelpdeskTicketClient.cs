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
/// y <c>POST /rest/api/3/issue/{key}/attachments</c>. Cada llamada va una vez y espera hasta <see cref="RequestTimeout"/>:
/// su HttpClient no tiene loggers, resiliencia ni redirecciones, porque los reintentos son del worker del envío. 2xx es
/// éxito; 408, 429, 5xx, timeout y fallas de red, incierto; el resto, rechazo. Ni los resultados ni las excepciones llevan
/// el token ni el cuerpo de la respuesta.
/// </summary>
internal sealed class JiraHelpdeskTicketClient(HttpClient httpClient, IOptions<HelpdeskOptions> options, TimeProvider timeProvider)
    : IHelpdeskTicketClient
{
    /// <summary>Lo que espera cada llamada, incluida la subida de una captura de hasta 5 MiB.</summary>
    internal static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(30);

    public async Task<HelpdeskTicketCreateResult> CreateAsync(HelpdeskTicketDraft draft, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var jira = Connection();
        var body = new JsonObject
        {
            ["fields"] = new JsonObject
            {
                ["project"] = new JsonObject { ["key"] = jira.Options.ProjectKey },
                ["issuetype"] = new JsonObject
                {
                    ["id"] = draft.Type == HelpdeskRequestType.Improvement ? jira.Options.ImprovementIssueTypeId : jira.Options.ProblemIssueTypeId,
                },
                ["summary"] = draft.Title,
                ["labels"] = new JsonArray([.. draft.Labels.Select(label => JsonValue.Create(label))]),
                ["description"] = JiraDocument.Of(draft),
            },
        };

        using var request = jira.Request(HttpMethod.Post, "rest/api/3/issue", Json(body));
        return await SendAsync(request, cancellationToken) switch
        {
            Reply.Success { Body: var json } when Read(json, root => root.GetProperty("key").GetString() ?? "") is { Length: > 0 } key =>
                new HelpdeskTicketCreateResult.Created(key),
            Reply.Refused { StatusCode: var status } => new HelpdeskTicketCreateResult.Rejected(status),
            _ => new HelpdeskTicketCreateResult.Uncertain(),
        };
    }

    public async Task<HelpdeskTicketFindResult> FindByLabelAsync(string label, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(label);
        if (label.Any(character => character is '"' or '\\' || char.IsWhiteSpace(character)))
        {
            throw new ArgumentException("A Jira label has no quotes, backslashes or spaces.", nameof(label));
        }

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
        CancellationToken cancellationToken)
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
        return await SendAsync(request, cancellationToken) switch
        {
            Reply.Success => new HelpdeskTicketAttachResult.Attached(),
            Reply.Refused { StatusCode: var status } => new HelpdeskTicketAttachResult.Rejected(status),
            _ => new HelpdeskTicketAttachResult.Uncertain(),
        };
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

    private async Task<Reply> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        using var deadline = new CancellationTokenSource(RequestTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseContentRead, linked.Token);
            var status = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                return new Reply.Success(await response.Content.ReadAsByteArrayAsync(linked.Token));
            }

            return status is 408 or 429 or >= 500 ? new Reply.Uncertain() : new Reply.Refused(status);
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

    private static T? Read<T>(byte[] json, Func<JsonElement, T> read)
        where T : class
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return read(document.RootElement);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException)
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

        public override string ToString() => $"JiraConnection {{ Site = {Site} }}";
    }

    private abstract record Reply
    {
        public sealed record Success(byte[] Body) : Reply;

        public sealed record Refused(int StatusCode) : Reply;

        public sealed record Uncertain : Reply;
    }
}
