using System.Net;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Jira;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// El cliente de Jira (REST v3) contra un HttpMessageHandler falso, sin Docker: cada llamada lleva su método, su ruta, el
/// Basic con el correo y el token, y su cuerpo; 2xx es éxito, 408, 429, 5xx, timeout y fallas de red son inciertos, y el
/// resto, rechazo. El token no aparece en ningún resultado ni excepción, y el cliente no tiene loggers ni reintentos.
/// </summary>
public sealed class JiraHelpdeskTicketClientTests
{
    private const string Token = "jira-secret-token-123";
    private const string Email = "soporte@example.com";
    private const string Site = "https://soporte.example.atlassian.net";
    private static readonly Guid RequestId = Guid.Parse("01938f2c-0000-7000-8000-000000000001");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly HelpdeskOptions Options = new()
    {
        Jira = new HelpdeskJiraOptions
        {
            BaseUrl = Site,
            ProjectKey = "SOP",
            ProblemIssueTypeId = "10001",
            ImprovementIssueTypeId = "10002",
            AccountEmail = Email,
            ApiToken = Token,
        },
        CustomerLabel = "cliente-pruebas",
    };

    private static string ExpectedBasic => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Email}:{Token}"));

    [Theory]
    [InlineData(HelpdeskRequestType.Problem, "10001")]
    [InlineData(HelpdeskRequestType.Improvement, "10002")]
    public async Task Create_posts_the_issue_with_its_type_labels_and_the_header_above_the_text(HelpdeskRequestType type, string issueTypeId)
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.Created, """{"id":"10132","key":"SOP-132","self":"https://x"}"""));
        var client = Create(handler);

        var result = await client.CreateAsync(Draft(type), Ct);

        Assert.Equal(new HelpdeskTicketCreateResult.Created("SOP-132"), result);
        var request = Assert.Single(handler.Requests);
        AssertCall(request, HttpMethod.Post, "/rest/api/3/issue");
        using var body = JsonDocument.Parse(request.Body);
        var fields = body.RootElement.GetProperty("fields");
        Assert.Equal("SOP", fields.GetProperty("project").GetProperty("key").GetString());
        Assert.Equal(issueTypeId, fields.GetProperty("issuetype").GetProperty("id").GetString());
        Assert.Equal("No anda el guardado", fields.GetProperty("summary").GetString());
        Assert.Equal(["cliente-pruebas", $"pedido-{RequestId:D}"], fields.GetProperty("labels").EnumerateArray().Select(x => x.GetString()));

        var description = fields.GetProperty("description");
        Assert.Equal("doc", description.GetProperty("type").GetString());
        Assert.Equal(1, description.GetProperty("version").GetInt32());
        var blocks = description.GetProperty("content").EnumerateArray().ToArray();
        var header = Text(blocks[0]);
        foreach (var part in new[] { "Ana Gómez", "ana@example.com", "Formularios", "/forms/42", "1.4.0+abc123", "0af7651916cd43dd8448eb211c80319c" })
        {
            Assert.Contains(part, header, StringComparison.Ordinal);
        }

        Assert.Equal("rule", blocks[1].GetProperty("type").GetString());
        var text = blocks[2].GetProperty("content").EnumerateArray().ToArray();
        Assert.Equal(["text", "hardBreak", "text"], text.Select(x => x.GetProperty("type").GetString()));
        Assert.Equal(("Al guardar sale un error.", "Pasa siempre."),
            (text[0].GetProperty("text").GetString(), text[2].GetProperty("text").GetString()));
    }

    [Fact]
    public async Task Search_posts_the_jql_of_the_project_and_the_request_label_and_finds_the_key()
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, """{"issues":[{"id":"10132","key":"SOP-132"}],"isLast":true}"""));
        var client = Create(handler);

        var result = await client.FindByLabelAsync(HelpdeskTicketDraft.RequestLabel(RequestId), Ct);

        Assert.Equal(new HelpdeskTicketFindResult.Found("SOP-132"), result);
        var request = Assert.Single(handler.Requests);
        AssertCall(request, HttpMethod.Post, "/rest/api/3/search/jql");
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal($"project = SOP AND labels = \"pedido-{RequestId:D}\"", body.RootElement.GetProperty("jql").GetString());
        Assert.Equal(["key"], body.RootElement.GetProperty("fields").EnumerateArray().Select(x => x.GetString()));
    }

    [Fact]
    public async Task An_empty_search_is_not_found()
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, """{"issues":[],"isLast":true}"""));

        var result = await Create(handler).FindByLabelAsync("pedido-x", Ct);

        Assert.IsType<HelpdeskTicketFindResult.NotFound>(result);
    }

    [Fact]
    public async Task The_attachment_names_come_from_the_issue_with_only_its_attachment_field()
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK,
            """{"key":"SOP-132","fields":{"attachment":[{"id":"1","filename":"pedido-1.png"},{"id":"2","filename":"pedido-2.jpg"}]}}"""));
        var client = Create(handler);

        var result = await client.ListAttachmentNamesAsync("SOP-132", Ct);

        var listed = Assert.IsType<HelpdeskTicketAttachmentsResult.Listed>(result);
        Assert.Equal(["pedido-1.png", "pedido-2.jpg"], listed.FileNames);
        var request = Assert.Single(handler.Requests);
        AssertCall(request, HttpMethod.Get, "/rest/api/3/issue/SOP-132");
        Assert.Equal("?fields=attachment", request.Uri.Query);
    }

    [Fact]
    public async Task An_attachment_goes_as_multipart_with_the_no_check_header()
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, """[{"id":"3","filename":"pedido-1.png"}]"""));
        var client = Create(handler);
        using var content = new MemoryStream([0x89, 0x50, 0x4E, 0x47]);

        var result = await client.AttachAsync("SOP-132", "pedido-1.png", "image/png", content, Ct);

        Assert.IsType<HelpdeskTicketAttachResult.Attached>(result);
        var request = Assert.Single(handler.Requests);
        AssertCall(request, HttpMethod.Post, "/rest/api/3/issue/SOP-132/attachments");
        Assert.Equal("no-check", request.AtlassianToken);
        Assert.Equal("multipart/form-data", request.ContentType);
        Assert.Contains("name=file", request.Body, StringComparison.Ordinal);
        Assert.Contains("filename=pedido-1.png", request.Body, StringComparison.Ordinal);
        Assert.Contains("Content-Type: image/png", request.Body, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(HttpStatusCode.Created, "success")]
    [InlineData(HttpStatusCode.BadRequest, "rejected")]
    [InlineData(HttpStatusCode.Unauthorized, "rejected")]
    [InlineData(HttpStatusCode.Forbidden, "rejected")]
    [InlineData(HttpStatusCode.NotFound, "rejected")]
    [InlineData(HttpStatusCode.RequestTimeout, "uncertain")]
    [InlineData(HttpStatusCode.TooManyRequests, "uncertain")]
    [InlineData(HttpStatusCode.InternalServerError, "uncertain")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "uncertain")]
    public async Task Each_status_is_a_success_a_rejection_or_uncertain(HttpStatusCode status, string expected)
    {
        foreach (var operation in Operations)
        {
            using var handler = new FakeJira(request => Json(status, SuccessBody(request)));

            var result = await operation(Create(handler));

            // A refused search cannot say there is no ticket (that would create a second one): it stays uncertain.
            var wanted = expected == "rejected" && result is HelpdeskTicketFindResult ? "uncertain" : expected;
            Assert.Equal(wanted, Kind(result) is "rejected" or "uncertain" ? Kind(result) : "success");
            Assert.Single(handler.Requests);
        }
    }

    [Fact]
    public async Task A_rejection_carries_its_status()
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.Forbidden, """{"errorMessages":["You do not have permission"]}"""));

        var result = await Create(handler).CreateAsync(Draft(HelpdeskRequestType.Problem), Ct);

        Assert.Equal(new HelpdeskTicketCreateResult.Rejected(403), result);
    }

    [Fact]
    public async Task A_network_failure_is_uncertain()
    {
        foreach (var operation in Operations)
        {
            using var handler = new FakeJira(_ => throw new HttpRequestException("Connection refused"));

            Assert.Equal("uncertain", Kind(await operation(Create(handler))));
        }
    }

    [Fact]
    public async Task A_success_with_a_body_it_cannot_read_is_uncertain()
    {
        foreach (var operation in Operations)
        {
            using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, "<html>not json</html>"));

            var kind = Kind(await operation(Create(handler)));

            // The attachment needs nothing from the body: Jira already answered 2xx.
            Assert.True(kind is "uncertain" or "attached", kind);
        }
    }

    [Fact]
    public async Task A_call_that_passes_its_timeout_is_uncertain()
    {
        foreach (var operation in Operations)
        {
            var time = new FakeTimeProvider();
            using var handler = new FakeJira(async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            var client = Create(handler, time);

            var pending = operation(client);
            await handler.Started.Task.WaitAsync(Ct);
            time.Advance(JiraHelpdeskTicketClient.RequestTimeout);

            Assert.Equal("uncertain", Kind(await pending));
        }
    }

    [Fact]
    public async Task The_cancellation_of_the_caller_is_not_a_result()
    {
        using var handler = new FakeJira(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var cancellation = new CancellationTokenSource();
        var pending = Create(handler).CreateAsync(Draft(HelpdeskRequestType.Problem), cancellation.Token);
        await handler.Started.Task.WaitAsync(Ct);

        await cancellation.CancelAsync();

        var exception = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.DoesNotContain(Token, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task No_result_exception_or_to_string_carries_the_token()
    {
        var texts = new List<string> { Options.ToString(), Options.Jira.ToString(), Draft(HelpdeskRequestType.Problem).ToString() };
        foreach (var status in new[] { HttpStatusCode.OK, HttpStatusCode.Created, HttpStatusCode.Unauthorized, HttpStatusCode.InternalServerError })
        {
            foreach (var operation in Operations)
            {
                using var handler = new FakeJira(request => Json(status, SuccessBody(request)));
                var client = Create(handler);
                texts.Add((await operation(client)).ToString()!);
                texts.Add(client.ToString()!);
            }
        }

        using (var failing = new FakeJira(_ => throw new InvalidOperationException("A bug in the handler")))
        {
            var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => Create(failing).CreateAsync(Draft(HelpdeskRequestType.Problem), Ct));
            texts.Add(exception.ToString());
        }

        var unconfigured = new JiraHelpdeskTicketClient(new HttpClient(), Microsoft.Extensions.Options.Options.Create(
            Options with { Jira = Options.Jira with { BaseUrl = null } }), TimeProvider.System);
        texts.Add((await Assert.ThrowsAsync<InvalidOperationException>(() => unconfigured.FindByLabelAsync("pedido-x", Ct))).ToString());

        Assert.All(texts, text =>
        {
            Assert.DoesNotContain(Token, text, StringComparison.Ordinal);
            Assert.DoesNotContain(ExpectedBasic, text, StringComparison.Ordinal);
        });
    }

    [Fact]
    public void The_client_does_not_receive_a_logger()
    {
        var parameters = typeof(JiraHelpdeskTicketClient).GetConstructors().SelectMany(constructor => constructor.GetParameters());

        Assert.DoesNotContain(parameters, parameter => typeof(ILogger).IsAssignableFrom(parameter.ParameterType));
    }

    // Aunque los demás clientes tuvieran la resiliencia estándar, la del de Jira se quita: un POST con 503 va una sola vez.
    [Fact]
    public async Task The_registered_client_has_no_retry_or_logging_handlers_and_sends_a_post_once()
    {
        var services = new ServiceCollection();
        services.ConfigureHttpClientDefaults(client => client.AddStandardResilienceHandler());
        services.AddSingleton(TimeProvider.System);
        services.AddLogging();
        services.AddHelpdeskInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Helpdesk:Jira:BaseUrl"] = Site,
            ["Helpdesk:Jira:ProjectKey"] = "SOP",
            ["Helpdesk:Jira:ProblemIssueTypeId"] = "10001",
            ["Helpdesk:Jira:ImprovementIssueTypeId"] = "10002",
            ["Helpdesk:Jira:AccountEmail"] = Email,
            ["Helpdesk:Jira:ApiToken"] = Token,
            ["Helpdesk:CustomerLabel"] = "cliente-pruebas",
        }).Build());
        using var unavailable = new FakeJira(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        services.ConfigureAll<HttpClientFactoryOptions>(options => options.HttpMessageHandlerBuilderActions.Add(builder => builder.PrimaryHandler = unavailable));
        await using var provider = services.BuildServiceProvider();

        var handlers = new List<string>();
        for (var handler = provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(HelpdeskInfrastructureRegistration.JiraHttpClientName);
            handler is DelegatingHandler delegating; handler = delegating.InnerHandler)
        {
            handlers.Add(handler.GetType().FullName!);
        }

        Assert.DoesNotContain(handlers, name => name.Contains("Resilience", StringComparison.Ordinal) || name.Contains("Logging", StringComparison.Ordinal));
        var result = await provider.GetRequiredService<IHelpdeskTicketClient>().CreateAsync(Draft(HelpdeskRequestType.Problem), Ct);
        Assert.IsType<HelpdeskTicketCreateResult.Uncertain>(result);
        Assert.Single(unavailable.Requests);
    }

    private static readonly Func<IHelpdeskTicketClient, Task<object>>[] Operations =
    [
        async client => await client.CreateAsync(Draft(HelpdeskRequestType.Problem), Ct),
        async client => await client.FindByLabelAsync("pedido-x", Ct),
        async client => await client.ListAttachmentNamesAsync("SOP-132", Ct),
        async client =>
        {
            using var content = new MemoryStream([1, 2, 3]);
            return await client.AttachAsync("SOP-132", "pedido-1.png", "image/png", content, Ct);
        },
    ];

    private static string Kind(object result) => result switch
    {
        HelpdeskTicketCreateResult.Rejected or HelpdeskTicketAttachmentsResult.Rejected or HelpdeskTicketAttachResult.Rejected => "rejected",
        HelpdeskTicketCreateResult.Uncertain or HelpdeskTicketFindResult.Uncertain or HelpdeskTicketAttachmentsResult.Uncertain
            or HelpdeskTicketAttachResult.Uncertain => "uncertain",
        HelpdeskTicketFindResult.NotFound => "not-found",
        HelpdeskTicketAttachResult.Attached => "attached",
        _ => "success",
    };

    private static string SuccessBody(HttpRequestMessage request) => request.RequestUri!.AbsolutePath switch
    {
        "/rest/api/3/issue" => """{"id":"10132","key":"SOP-132"}""",
        "/rest/api/3/search/jql" => """{"issues":[{"id":"10132","key":"SOP-132"}]}""",
        "/rest/api/3/issue/SOP-132" => """{"key":"SOP-132","fields":{"attachment":[]}}""",
        _ => """[{"id":"3","filename":"pedido-1.png"}]""",
    };

    private static HelpdeskTicketDraft Draft(HelpdeskRequestType type) => new(
        type,
        "No anda el guardado",
        "Al guardar sale un error.\r\nPasa siempre.",
        ["cliente-pruebas", HelpdeskTicketDraft.RequestLabel(RequestId)],
        new HelpdeskTicketHeader("Ana Gómez", "ana@example.com", "Formularios", "/forms/42", "1.4.0+abc123", "0af7651916cd43dd8448eb211c80319c"));

    private static JiraHelpdeskTicketClient Create(FakeJira handler, TimeProvider? time = null) =>
        new(new HttpClient(handler, disposeHandler: false), Microsoft.Extensions.Options.Options.Create(Options), time ?? TimeProvider.System);

    private static void AssertCall(RecordedRequest request, HttpMethod method, string path)
    {
        Assert.Equal(method, request.Method);
        Assert.Equal(Site + path, request.Uri.GetLeftPart(UriPartial.Path));
        Assert.Equal(("Basic", ExpectedBasic), (request.AuthorizationScheme, request.AuthorizationParameter));
    }

    private static string Text(JsonElement block) => string.Concat(block.GetProperty("content").EnumerateArray()
        .Select(node => node.TryGetProperty("text", out var text) ? text.GetString() : "\n"));

    private static HttpResponseMessage Json(HttpStatusCode status, string body) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private sealed record RecordedRequest(HttpMethod Method, Uri Uri, string? AuthorizationScheme, string? AuthorizationParameter,
        string? AtlassianToken, string? ContentType, string Body);

    private sealed class FakeJira(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public FakeJira(Func<HttpRequestMessage, HttpResponseMessage> respond)
            : this((request, _) => Task.FromResult(respond(request)))
        {
        }

        public List<RecordedRequest> Requests { get; } = [];

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add(new RecordedRequest(request.Method, request.RequestUri!, request.Headers.Authorization?.Scheme,
                request.Headers.Authorization?.Parameter,
                request.Headers.TryGetValues("X-Atlassian-Token", out var values) ? string.Join(",", values) : null,
                request.Content?.Headers.ContentType?.MediaType, body));
            Started.TrySetResult();
            return await respond(request, cancellationToken);
        }
    }
}
