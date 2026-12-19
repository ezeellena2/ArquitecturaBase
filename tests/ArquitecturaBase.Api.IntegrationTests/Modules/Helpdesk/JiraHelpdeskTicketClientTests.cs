using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Caching;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Jira;
using ArquitecturaBase.Infrastructure.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using OptionsFactory = Microsoft.Extensions.Options.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// El cliente de Jira (REST v3) contra un HttpMessageHandler falso, sin Docker: cada llamada lleva su método, su ruta, el
/// Basic con el correo y el token, y su cuerpo; 2xx es éxito, 408, 429, 5xx, timeout y fallas de red son inciertos, y el
/// resto, rechazo. El token no aparece en ningún resultado ni excepción, y el cliente no tiene loggers ni reintentos. Las
/// opciones de la clasificación y el alta con ellas (fase 5) van también contra el Jira simulado de los tests.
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
        // Without a classification, the ticket goes as before: no component, no priority and no «Clasificación» line.
        Assert.False(fields.TryGetProperty("components", out _));
        Assert.False(fields.TryGetProperty("priority", out _));

        var description = fields.GetProperty("description");
        Assert.Equal("doc", description.GetProperty("type").GetString());
        Assert.Equal(1, description.GetProperty("version").GetInt32());
        var blocks = description.GetProperty("content").EnumerateArray().ToArray();
        var header = Text(blocks[0]);
        foreach (var part in new[] { "Ana Gómez", "ana@example.com", "Formularios", "/forms/42", "1.4.0+abc123", "0af7651916cd43dd8448eb211c80319c" })
        {
            Assert.Contains(part, header, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Clasificación", header, StringComparison.Ordinal);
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

    [Fact]
    public async Task An_attachment_with_a_longer_timeout_waits_past_thirty_seconds_and_stops_at_its_own_deadline()
    {
        var time = new FakeTimeProvider();
        using var handler = new FakeJira(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var client = Create(handler, time);
        using var content = new MemoryStream([0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p']);

        var pending = client.AttachAsync("SOP-132", "video-1.mp4", "video/mp4", content, Ct, TimeSpan.FromMinutes(10));
        await handler.Started.Task.WaitAsync(Ct);

        time.Advance(TimeSpan.FromMinutes(5));
        await Task.Yield();
        Assert.False(pending.IsCompleted);

        time.Advance(TimeSpan.FromMinutes(5));
        Assert.IsType<HelpdeskTicketAttachResult.Uncertain>(await pending);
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
        services.AddSingleton(OptionsFactory.Create(new LoginCodeHashOptions { HashKey = Convert.ToBase64String(new byte[32]) }));
        services.AddSingleton(provider => new RedisCache(DroppedSocketRedis.Create(),
            provider.GetRequiredService<IServiceScopeFactory>(),
            OptionsFactory.Create(new RedisCacheOptions { KeyPrefix = "jira-client-test" }),
            provider.GetRequiredService<ILogger<RedisCache>>(), TimeProvider.System));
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

    private const string ChangesJql = "project = SOP AND labels = \"cliente-pruebas\"";

    [Fact]
    public async Task Changed_tickets_search_the_label_of_the_installation_with_the_window_relative_to_jira_and_the_status_and_category_date()
    {
        const string Body = """
            {"issues":[{"id":"1","key":"SOP-7","fields":{"status":{"name":"X","statusCategory":{"key":"done"}},"statuscategorychangedate":"2026-12-02T10:12:33.123-0300"}}],"isLast":true}
            """;
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, Body));

        var result = await Create(handler).ListChangedAsync("cliente-pruebas", 15, Ct);

        Assert.Equal(
            [new HelpdeskTicketChange("SOP-7", HelpdeskTicketStatus.Done, new DateTime(2026, 12, 2, 13, 12, 33, 123, DateTimeKind.Utc))],
            Assert.IsType<HelpdeskTicketChangesResult.Listed>(result).Tickets);
        var request = Assert.Single(handler.Requests);
        AssertCall(request, HttpMethod.Post, "/rest/api/3/search/jql");
        using var body = JsonDocument.Parse(request.Body);
        Assert.Equal(ChangesJql + " AND updated >= \"-15m\"", body.RootElement.GetProperty("jql").GetString());
        Assert.Equal(["status", "statuscategorychangedate"], body.RootElement.GetProperty("fields").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(JiraHelpdeskTicketClient.PageSize, body.RootElement.GetProperty("maxResults").GetInt32());
        Assert.False(body.RootElement.TryGetProperty("nextPageToken", out _));
    }

    [Fact]
    public async Task Checking_a_ticket_asks_its_status_and_when_it_changed_and_distinguishes_existing_404_and_unavailable()
    {
        using var ok = new FakeJira(_ => Json(HttpStatusCode.OK,
            """{"key":"SOP-7","fields":{"status":{"statusCategory":{"key":"done"}},"statuscategorychangedate":"2026-12-02T10:12:33.123-0300"}}"""));
        Assert.Equal(new HelpdeskTicketPresenceResult.Exists(HelpdeskTicketStatus.Done, new DateTime(2026, 12, 2, 13, 12, 33, 123, DateTimeKind.Utc)),
            await Create(ok).CheckTicketAsync("SOP-7", Ct));
        var call = Assert.Single(ok.Requests);
        AssertCall(call, HttpMethod.Get, "/rest/api/3/issue/SOP-7");
        Assert.Equal("?fields=status,statuscategorychangedate", call.Uri.Query);

        using var open = new FakeJira(_ => Json(HttpStatusCode.OK, """{"key":"SOP-7","fields":{"status":{"statusCategory":{"key":"indeterminate"}}}}"""));
        Assert.Equal(new HelpdeskTicketPresenceResult.Exists(HelpdeskTicketStatus.InProgress), await Create(open).CheckTicketAsync("SOP-7", Ct));

        using var missing = new FakeJira(_ => Json(HttpStatusCode.NotFound, "{}"));
        Assert.IsType<HelpdeskTicketPresenceResult.NotFound>(await Create(missing).CheckTicketAsync("SOP-7", Ct));

        foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.ServiceUnavailable })
        {
            using var unavailable = new FakeJira(_ => Json(status, "{}"));
            Assert.IsType<HelpdeskTicketPresenceResult.Unavailable>(await Create(unavailable).CheckTicketAsync("SOP-7", Ct));
        }
    }

    [Fact]
    public async Task Reopening_a_done_ticket_reads_its_status_and_posts_the_first_transition_to_a_to_do_status()
    {
        using var handler = new FakeJira(request => (request.Method.Method, request.RequestUri!.PathAndQuery) switch
        {
            ("GET", "/rest/api/3/issue/SOP-7?fields=status") => Json(HttpStatusCode.OK, """{"key":"SOP-7","fields":{"status":{"statusCategory":{"key":"done"}}}}"""),
            ("GET", "/rest/api/3/issue/SOP-7/transitions") => Json(HttpStatusCode.OK, """
                {"transitions":[{"id":"31","name":"Reabrir en curso","to":{"statusCategory":{"key":"indeterminate"}}},{"id":"11","name":"Por hacer","to":{"statusCategory":{"key":"new"}}},{"id":"41","name":"Backlog","to":{"statusCategory":{"key":"new"}}}]}
                """),
            ("POST", "/rest/api/3/issue/SOP-7/transitions") => new HttpResponseMessage(HttpStatusCode.NoContent),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });

        Assert.IsType<HelpdeskTicketReopenResult.Reopened>(await Create(handler).ReopenAsync("SOP-7", Ct));

        Assert.Equal(3, handler.Requests.Count);
        AssertCall(handler.Requests[0], HttpMethod.Get, "/rest/api/3/issue/SOP-7");
        Assert.Equal("?fields=status", handler.Requests[0].Uri.Query);
        AssertCall(handler.Requests[1], HttpMethod.Get, "/rest/api/3/issue/SOP-7/transitions");
        AssertCall(handler.Requests[2], HttpMethod.Post, "/rest/api/3/issue/SOP-7/transitions");
        using var body = JsonDocument.Parse(handler.Requests[2].Body);
        Assert.Equal("11", body.RootElement.GetProperty("transition").GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("new")]
    [InlineData("indeterminate")]
    public async Task A_ticket_that_is_not_done_is_already_open_and_its_transitions_are_not_asked(string category)
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK,
            """{"key":"SOP-7","fields":{"status":{"statusCategory":{"key":"CATEGORY"}}}}""".Replace("CATEGORY", category, StringComparison.Ordinal)));

        Assert.IsType<HelpdeskTicketReopenResult.AlreadyOpen>(await Create(handler).ReopenAsync("SOP-7", Ct));
        AssertCall(Assert.Single(handler.Requests), HttpMethod.Get, "/rest/api/3/issue/SOP-7");
    }

    // Without «Transicionar incidencias» Jira does not answer 403: it lists no transitions.
    [Theory]
    [InlineData("""[{"id":"31","to":{"statusCategory":{"key":"indeterminate"}}}]""")]
    [InlineData("[]")]
    public async Task Without_a_transition_to_a_to_do_status_the_reopening_is_rejected_without_moving_anything(string transitions)
    {
        using var handler = new FakeJira(request => request.RequestUri!.AbsolutePath.EndsWith("/transitions", StringComparison.Ordinal)
            ? Json(HttpStatusCode.OK, "{\"transitions\":" + transitions + "}")
            : Json(HttpStatusCode.OK, """{"key":"SOP-7","fields":{"status":{"statusCategory":{"key":"done"}}}}"""));

        Assert.Equal(new HelpdeskTicketReopenResult.Rejected(null), await Create(handler).ReopenAsync("SOP-7", Ct));
        Assert.DoesNotContain(handler.Requests, request => request.Method == HttpMethod.Post);
    }

    [Theory]
    [InlineData("POST", HttpStatusCode.Forbidden, "rejected-403")]
    [InlineData("GET-transitions", HttpStatusCode.Forbidden, "rejected-403")]
    [InlineData("GET-status", HttpStatusCode.NotFound, "rejected-404")]
    [InlineData("POST", HttpStatusCode.ServiceUnavailable, "uncertain")]
    [InlineData("GET-transitions", HttpStatusCode.TooManyRequests, "uncertain")]
    [InlineData("GET-status", HttpStatusCode.InternalServerError, "uncertain")]
    public async Task A_failing_call_of_the_reopening_is_rejected_by_a_4xx_or_uncertain(string failing,
        HttpStatusCode status, string expected)
    {
        using var handler = new FakeJira(request =>
        {
            var step = request.Method == HttpMethod.Post ? "POST"
                : request.RequestUri!.AbsolutePath.EndsWith("/transitions", StringComparison.Ordinal) ? "GET-transitions" : "GET-status";
            if (step == failing) return Json(status, "{}");
            return step switch
            {
                "GET-status" => Json(HttpStatusCode.OK, """{"key":"SOP-7","fields":{"status":{"statusCategory":{"key":"done"}}}}"""),
                "GET-transitions" => Json(HttpStatusCode.OK, """{"transitions":[{"id":"11","to":{"statusCategory":{"key":"new"}}}]}"""),
                _ => new HttpResponseMessage(HttpStatusCode.NoContent),
            };
        });

        var result = await Create(handler).ReopenAsync("SOP-7", Ct);

        Assert.Equal(expected, result switch
        {
            HelpdeskTicketReopenResult.Rejected { StatusCode: { } code } => "rejected-" + code.ToString(CultureInfo.InvariantCulture),
            HelpdeskTicketReopenResult.Uncertain => "uncertain",
            _ => result.ToString(),
        });
    }

    [Fact]
    public async Task A_reopening_call_that_passes_its_timeout_or_reads_an_unreadable_status_is_uncertain()
    {
        var time = new FakeTimeProvider();
        using var hanging = new FakeJira(async (_, cancellationToken) =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var pending = Create(hanging, time).ReopenAsync("SOP-7", Ct);
        await hanging.Started.Task.WaitAsync(Ct);
        time.Advance(JiraHelpdeskTicketClient.RequestTimeout);
        Assert.IsType<HelpdeskTicketReopenResult.Uncertain>(await pending);

        using var unreadable = new FakeJira(_ => Json(HttpStatusCode.OK, "<html>"));
        Assert.IsType<HelpdeskTicketReopenResult.Uncertain>(await Create(unreadable).ReopenAsync("SOP-7", Ct));
    }

    [Fact]
    public async Task The_simulated_jira_reopens_a_done_ticket_once_and_can_list_no_transitions_or_lose_the_move()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero));
        using var jira = new SimulatedJira(clock, Email, Token);
        jira.AddIssue("SOP-7", "cliente-pruebas");
        jira.SetStatus("SOP-7", "done");
        var client = Create(jira);

        Assert.IsType<HelpdeskTicketReopenResult.Reopened>(await client.ReopenAsync("SOP-7", Ct));
        Assert.Equal(("new", 1), (jira.Issues.Single().CategoryKey, jira.TransitionCalls));
        Assert.IsType<HelpdeskTicketReopenResult.AlreadyOpen>(await client.ReopenAsync("SOP-7", Ct));
        Assert.Equal(1, jira.TransitionCalls);

        jira.SetStatus("SOP-7", "done");
        jira.WithoutTransitionPermission = true;
        Assert.Equal(new HelpdeskTicketReopenResult.Rejected(null), await client.ReopenAsync("SOP-7", Ct));
        Assert.Equal(("done", 1), (jira.Issues.Single().CategoryKey, jira.TransitionCalls));

        jira.WithoutTransitionPermission = false;
        jira.LoseNextTransitionResponse();
        Assert.IsType<HelpdeskTicketReopenResult.Uncertain>(await client.ReopenAsync("SOP-7", Ct));
        Assert.Equal("new", jira.Issues.Single().CategoryKey);
        Assert.IsType<HelpdeskTicketReopenResult.AlreadyOpen>(await client.ReopenAsync("SOP-7", Ct));
    }

    [Fact]
    public async Task Changed_tickets_without_a_window_search_all_of_the_label()
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, ChangesBody()));

        var result = await Create(handler).ListChangedAsync("cliente-pruebas", null, Ct);

        Assert.Empty(Assert.IsType<HelpdeskTicketChangesResult.Listed>(result).Tickets);
        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        Assert.Equal(ChangesJql, body.RootElement.GetProperty("jql").GetString());
    }

    [Fact]
    public async Task Changed_tickets_follow_the_next_page_token_until_the_last_page()
    {
        var page = 0;
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, ++page == 1
            ? NotLast(ChangesBody(("SOP-1", "new")), "token-2")
            : ChangesBody(("SOP-2", "done"))));

        var result = await Create(handler).ListChangedAsync("cliente-pruebas", null, Ct);

        Assert.Equal(["SOP-1", "SOP-2"], Assert.IsType<HelpdeskTicketChangesResult.Listed>(result).Tickets.Select(ticket => ticket.Key));
        Assert.Equal(2, handler.Requests.Count);
        using var first = JsonDocument.Parse(handler.Requests[0].Body);
        using var second = JsonDocument.Parse(handler.Requests[1].Body);
        Assert.False(first.RootElement.TryGetProperty("nextPageToken", out _));
        Assert.Equal("token-2", second.RootElement.GetProperty("nextPageToken").GetString());
    }

    [Theory]
    [InlineData("new", HelpdeskTicketStatus.ToDo)]
    [InlineData("indeterminate", HelpdeskTicketStatus.InProgress)]
    [InlineData("done", HelpdeskTicketStatus.Done)]
    [InlineData("undefined", HelpdeskTicketStatus.ToDo)]
    public async Task The_status_category_decides_the_ticket_status(string category, HelpdeskTicketStatus expected)
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, ChangesBody(("SOP-7", category))));

        var result = await Create(handler).ListChangedAsync("cliente-pruebas", null, Ct);

        Assert.Equal(expected, Assert.Single(Assert.IsType<HelpdeskTicketChangesResult.Listed>(result).Tickets).Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public async Task A_window_of_less_than_a_minute_is_a_bug(int minutes)
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, ChangesBody()));

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Create(handler).ListChangedAsync("cliente-pruebas", minutes, Ct));
        Assert.Empty(handler.Requests);
    }

    [Theory]
    [InlineData("bad\"label")]
    [InlineData("two words")]
    public async Task A_label_that_could_change_the_jql_is_a_bug(string label)
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, ChangesBody()));

        await Assert.ThrowsAsync<ArgumentException>(() => Create(handler).ListChangedAsync(label, null, Ct));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task A_rejected_page_of_changes_is_a_rejection_and_a_failing_second_page_is_uncertain()
    {
        using var rejected = new FakeJira(_ => Json(HttpStatusCode.BadRequest, "{}"));
        Assert.Equal(new HelpdeskTicketChangesResult.Rejected(400), await Create(rejected).ListChangedAsync("cliente-pruebas", 5, Ct));

        var page = 0;
        using var failing = new FakeJira(_ => ++page == 1
            ? Json(HttpStatusCode.OK, NotLast(ChangesBody(("SOP-1", "new")), "t"))
            : Json(HttpStatusCode.ServiceUnavailable, "{}"));
        Assert.IsType<HelpdeskTicketChangesResult.Uncertain>(await Create(failing).ListChangedAsync("cliente-pruebas", 5, Ct));
    }

    [Fact]
    public async Task Customer_comments_come_page_by_page_and_only_the_ones_for_the_person_leave_without_the_marker()
    {
        var first = string.Join(',', Enumerable.Range(0, JiraHelpdeskTicketClient.PageSize)
            .Select(index => CommentJson((20000 + index).ToString(System.Globalization.CultureInfo.InvariantCulture),
                index == 0 ? "#cliente Ya lo vemos" : "nota interna", "2026-12-02T10:12:33.123+0000")));
        var bodies = new Queue<string>([
            $$"""{"startAt":0,"maxResults":100,"total":101,"comments":[{{first}}]}""",
            $$"""{"startAt":100,"maxResults":100,"total":101,"comments":[{{CommentJson("30001", "#CLIENTE: Listo, probalo", "2026-12-02T10:12:33.123-0300")}}]}""",
        ]);
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, bodies.Dequeue()));

        var result = await Create(handler).ListCustomerCommentsAsync("SOP-7", Ct);

        var listed = Assert.IsType<HelpdeskCustomerCommentsResult.Listed>(result);
        Assert.Equal(
            [("20000", "Ya lo vemos", new DateTime(2026, 12, 2, 10, 12, 33, 123, DateTimeKind.Utc)),
                ("30001", "Listo, probalo", new DateTime(2026, 12, 2, 13, 12, 33, 123, DateTimeKind.Utc))],
            listed.Comments.Select(comment => (comment.JiraCommentId, comment.Text, comment.WrittenAtUtc)));
        Assert.Equal(DateTimeKind.Utc, listed.Comments[1].WrittenAtUtc.Kind);
        Assert.Equal(2, handler.Requests.Count);
        AssertCall(handler.Requests[0], HttpMethod.Get, "/rest/api/3/issue/SOP-7/comment");
        Assert.Equal("?startAt=0&maxResults=100&orderBy=created", handler.Requests[0].Uri.Query);
        Assert.Equal("?startAt=100&maxResults=100&orderBy=created", handler.Requests[1].Uri.Query);
        Assert.DoesNotContain("probalo", listed.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_page_with_zero_total_confirms_an_empty_history_and_an_absent_marker()
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, CommentPage(0, 0)));
        var client = Create(handler);

        var result = await client.ListCustomerCommentsAsync("SOP-7", Ct);

        Assert.Empty(Assert.IsType<HelpdeskCustomerCommentsResult.Listed>(result).Comments);
        Assert.IsType<HelpdeskCommentFindResult.NotFound>(await client.FindCommentAsync("SOP-7", "respuesta-abc", Ct));
    }

    public static TheoryData<string[]> IncompleteCommentPages => new()
    {
        new[] { CommentPage(0, 1) },
        new[] { CommentPage(0, 2, "1"), CommentPage(1, 2) },
        new[] { CommentPage(0, 2, "1", "1") },
        new[] { CommentPage(0, 2, "1"), CommentPage(1, 2, "1") },
        new[] { CommentPage(0, 2, "1"), CommentPage(0, 2, "2") },
        new[] { CommentPage(0, 2, "1"), CommentPage(2, 2, "2") },
        new[] { CommentPage(0, 3, "1"), CommentPage(1, 2, "2") },
        new[] { CommentPage(0, 1, "1", "2") },
        new[] { CommentPage(0, -1) },
        new[] { """{"startAt":0,"maxResults":100,"total":2147483648,"comments":[]}""" },
    };

    [Theory]
    [MemberData(nameof(IncompleteCommentPages))]
    public async Task Incomplete_pages_confirm_neither_the_history_nor_the_absence_of_a_marker(string[] pages)
    {
        var bodies = new Queue<string>(pages.Concat(pages));
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, bodies.Dequeue()));
        var client = Create(handler);

        var history = await client.ListCustomerCommentsAsync("SOP-7", Ct);
        var marker = await client.FindCommentAsync("SOP-7", "respuesta-abc", Ct);

        Assert.IsType<HelpdeskCustomerCommentsResult.Uncertain>(history);
        Assert.IsType<HelpdeskCommentFindResult.Uncertain>(marker);
        Assert.Empty(bodies);
    }

    [Fact]
    public async Task The_text_of_a_comment_is_read_from_its_paragraphs_and_breaks()
    {
        const string Body = """
            {"startAt":0,"maxResults":100,"total":1,"comments":[{"id":"10","created":"2026-12-02T10:00:00.000+0000","body":{"type":"doc","version":1,"content":[
            {"type":"paragraph","content":[{"type":"text","text":"#cliente Primera"},{"type":"hardBreak"},{"type":"text","text":"línea"}]},
            {"type":"paragraph","content":[{"type":"text","text":"Segundo "},{"type":"mention","attrs":{"id":"1","text":"@Ana"}}]}]}}]}
            """;
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, Body));

        var result = await Create(handler).ListCustomerCommentsAsync("SOP-7", Ct);

        Assert.Equal("Primera\nlínea\nSegundo @Ana", Assert.Single(Assert.IsType<HelpdeskCustomerCommentsResult.Listed>(result).Comments).Text);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, 404)]
    [InlineData(HttpStatusCode.Forbidden, 403)]
    public async Task A_rejected_read_of_comments_is_a_rejection(HttpStatusCode status, int code)
    {
        using var handler = new FakeJira(_ => Json(status, "{}"));

        Assert.Equal(new HelpdeskCustomerCommentsResult.Rejected(code), await Create(handler).ListCustomerCommentsAsync("SOP-7", Ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task A_failing_read_of_comments_is_uncertain_and_a_second_page_failing_too(HttpStatusCode status)
    {
        using var handler = new FakeJira(_ => Json(status, "{}"));
        Assert.IsType<HelpdeskCustomerCommentsResult.Uncertain>(await Create(handler).ListCustomerCommentsAsync("SOP-7", Ct));

        var page = 0;
        using var second = new FakeJira(_ => ++page == 1
            ? Json(HttpStatusCode.OK, $$"""{"startAt":0,"maxResults":1,"total":2,"comments":[{{CommentJson("1", "#cliente a", "2026-12-02T10:00:00.000+0000")}}]}""")
            : Json(status, "{}"));
        Assert.IsType<HelpdeskCustomerCommentsResult.Uncertain>(await Create(second).ListCustomerCommentsAsync("SOP-7", Ct));
    }

    [Fact]
    public async Task A_comment_is_found_by_its_marker_in_any_comment_not_only_the_ones_for_the_person()
    {
        var body = $$"""{"startAt":0,"maxResults":100,"total":2,"comments":[{{CommentJson("1", "nota", "2026-12-02T10:00:00.000+0000")}},{{CommentJson("2", "Respondió: Ana\nMarca: respuesta-abc\nHola", "2026-12-02T10:00:00.000+0000")}}]}""";
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK, body));

        var result = await Create(handler).FindCommentAsync("SOP-7", "respuesta-abc", Ct);

        Assert.Equal(new HelpdeskCommentFindResult.Found("2"), result);
        AssertCall(Assert.Single(handler.Requests), HttpMethod.Get, "/rest/api/3/issue/SOP-7/comment");
    }

    [Fact]
    public async Task A_comment_without_the_marker_is_not_found_and_a_refused_read_is_uncertain()
    {
        using var empty = new FakeJira(_ => Json(HttpStatusCode.OK,
            $$"""{"startAt":0,"maxResults":100,"total":1,"comments":[{{CommentJson("1", "nota", "2026-12-02T10:00:00.000+0000")}}]}"""));
        Assert.IsType<HelpdeskCommentFindResult.NotFound>(await Create(empty).FindCommentAsync("SOP-7", "respuesta-abc", Ct));

        foreach (var status in new[] { HttpStatusCode.NotFound, HttpStatusCode.BadRequest, HttpStatusCode.InternalServerError })
        {
            using var refused = new FakeJira(_ => Json(status, "{}"));
            Assert.IsType<HelpdeskCommentFindResult.Uncertain>(await Create(refused).FindCommentAsync("SOP-7", "respuesta-abc", Ct));
        }
    }

    [Fact]
    public async Task A_comment_posts_the_adf_with_who_answered_the_marker_and_the_text_and_returns_its_id()
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.Created, """{"id":"10555","body":{}}"""));

        var result = await Create(handler).CommentAsync("SOP-7", new HelpdeskCommentDraft("Ana Gómez", "Hola\nGracias", "respuesta-abc"), Ct);

        Assert.Equal(new HelpdeskCommentCreateResult.Created("10555"), result);
        var request = Assert.Single(handler.Requests);
        AssertCall(request, HttpMethod.Post, "/rest/api/3/issue/SOP-7/comment");
        Assert.Equal("application/json", request.ContentType);
        using var body = JsonDocument.Parse(request.Body);
        var document = body.RootElement.GetProperty("body");
        Assert.Equal("doc", document.GetProperty("type").GetString());
        Assert.Equal(1, document.GetProperty("version").GetInt32());
        var blocks = document.GetProperty("content").EnumerateArray().ToArray();
        Assert.Equal("Respondió: Ana Gómez\nMarca: respuesta-abc", Text(blocks[0]));
        Assert.Equal("rule", blocks[1].GetProperty("type").GetString());
        Assert.Equal("Hola\nGracias", Text(blocks[2]));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "rejected")]
    [InlineData(HttpStatusCode.NotFound, "rejected")]
    [InlineData(HttpStatusCode.RequestTimeout, "uncertain")]
    [InlineData(HttpStatusCode.InternalServerError, "uncertain")]
    public async Task A_comment_that_fails_is_a_rejection_or_uncertain_by_its_status(HttpStatusCode status, string expected)
    {
        using var handler = new FakeJira(_ => Json(status, "{}"));

        var result = await Create(handler).CommentAsync("SOP-7", new HelpdeskCommentDraft("Ana", "Hola", "respuesta-abc"), Ct);

        Assert.Equal(expected, ConversationKind(result));
        if (result is HelpdeskCommentCreateResult.Rejected rejected) Assert.Equal((int)status, rejected.StatusCode);
    }

    [Fact]
    public async Task The_new_calls_are_uncertain_on_a_network_failure_an_unreadable_success_and_a_timeout()
    {
        foreach (var operation in ConversationOperations)
        {
            using var network = new FakeJira(_ => throw new HttpRequestException("Connection refused"));
            Assert.Equal("uncertain", ConversationKind(await operation(Create(network))));

            // Options Jira answers but cannot be read are refused for good: asking again gives the same.
            using var unreadable = new FakeJira(_ => Json(HttpStatusCode.OK, "<html>not json</html>"));
            var read = await operation(Create(unreadable));
            Assert.Equal(read is HelpdeskClassificationOptionsResult ? "rejected" : "uncertain", ConversationKind(read));

            var time = new FakeTimeProvider();
            using var slow = new FakeJira(async (_, cancellationToken) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK);
            });
            var pending = operation(Create(slow, time));
            await slow.Started.Task.WaitAsync(Ct);
            time.Advance(JiraHelpdeskTicketClient.RequestTimeout);
            Assert.Equal("uncertain", ConversationKind(await pending));
        }
    }

    [Fact]
    public async Task Comment_for_me_too_adhesion_posts_the_spanish_join_header_above_a_mi_tambien_me_pasa_and_optional_text()
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.Created, """{"id":"10999"}"""));
        var client = Create(handler);

        var withText = await client.CommentAsync("SOP-132", new HelpdeskCommentDraft(
            "Bruno Pruebas",
            "También me pasa en el cierre.",
            "respuesta-111",
            HelpdeskReplyKind.MeToo,
            "bruno@example.com",
            "Formularios",
            "/forms/1",
            "abc1234",
            "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01"), Ct);
        var withoutText = await client.CommentAsync("SOP-132", new HelpdeskCommentDraft(
            "Carla Pruebas",
            "",
            "respuesta-222",
            HelpdeskReplyKind.MeToo,
            "carla@example.com",
            "Pedidos",
            "/orders",
            "abc1234",
            null), Ct);

        Assert.IsType<HelpdeskCommentCreateResult.Created>(withText);
        Assert.IsType<HelpdeskCommentCreateResult.Created>(withoutText);
        Assert.Equal(2, handler.Requests.Count);

        using var firstDoc = JsonDocument.Parse(handler.Requests[0].Body);
        var firstText = JiraDocument.TextOf(firstDoc.RootElement.GetProperty("body"));
        Assert.Equal(
            "Se sumó: Bruno Pruebas (bruno@example.com)\nPantalla: Formularios (/forms/1)\nVersión: abc1234\nÚltimo error: 00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01\nMarca: respuesta-111\n\nA mí también me pasa.\nTambién me pasa en el cierre.",
            firstText);

        using var secondDoc = JsonDocument.Parse(handler.Requests[1].Body);
        var secondText = JiraDocument.TextOf(secondDoc.RootElement.GetProperty("body"));
        Assert.Equal(
            "Se sumó: Carla Pruebas (carla@example.com)\nPantalla: Pedidos (/orders)\nVersión: abc1234\nMarca: respuesta-222\n\nA mí también me pasa.",
            secondText);
    }

    [Fact]
    public async Task No_result_of_the_new_calls_carries_the_token_or_a_comment_text()
    {
        var texts = new List<string>();
        foreach (var status in new[] { HttpStatusCode.OK, HttpStatusCode.Unauthorized, HttpStatusCode.InternalServerError })
        {
            foreach (var operation in ConversationOperations)
            {
                using var handler = new FakeJira(request => Json(status, ConversationBody(request)));
                texts.Add((await operation(Create(handler))).ToString()!);
            }
        }

        texts.Add(new HelpdeskCommentDraft("Ana Gómez", "secreto del texto", "respuesta-abc").ToString());
        texts.Add((AssistantChoice("10100", "2") with { Reason = "secreto del motivo" }).ToString());
        Assert.All(texts, text =>
        {
            Assert.DoesNotContain(Token, text, StringComparison.Ordinal);
            Assert.DoesNotContain(ExpectedBasic, text, StringComparison.Ordinal);
            Assert.DoesNotContain("secreto", text, StringComparison.Ordinal);
            Assert.DoesNotContain("Ana Gómez", text, StringComparison.Ordinal);
            Assert.DoesNotContain("nota interna", text, StringComparison.Ordinal);
        });
    }

    // Fase 5: the options of the classification and the ticket created with them, against the simulated Jira and the fake.

    [Fact]
    public async Task The_options_are_the_components_and_the_priorities_of_every_page_of_the_creation_screen_with_their_descriptions()
    {
        using var jira = Simulated();
        var forms = jira.AddComponent("Formularios", "Los formularios y sus respuestas.");
        var access = jira.AddComponent("Ingreso");
        var highest = jira.AddPriority("Altísima", "Nadie puede usar la app.");
        var high = jira.AddPriority("Alta", "Una tarea principal no anda.");
        var low = jira.AddPriority("Baja");
        jira.FieldPageLimit = 2;

        var result = await Against(jira).ListClassificationOptionsAsync(HelpdeskRequestType.Improvement, Ct);

        var options = Assert.IsType<HelpdeskClassificationOptionsResult.Listed>(result).Options;
        Assert.Equal(
            [new HelpdeskClassificationOption(forms, "Formularios", "Los formularios y sus respuestas."), new HelpdeskClassificationOption(access, "Ingreso", "")],
            options.Components);
        Assert.Equal(
            [
                new HelpdeskClassificationOption(highest, "Altísima", "Nadie puede usar la app."),
                new HelpdeskClassificationOption(high, "Alta", "Una tarea principal no anda."),
                new HelpdeskClassificationOption(low, "Baja", ""),
            ],
            options.Priorities);
    }

    [Fact]
    public async Task Without_components_the_options_are_only_the_priorities()
    {
        using var jira = Simulated();
        var medium = jira.AddPriority("Media", "Molesta, pero se puede seguir.");

        var result = await Against(jira).ListClassificationOptionsAsync(HelpdeskRequestType.Problem, Ct);

        var options = Assert.IsType<HelpdeskClassificationOptionsResult.Listed>(result).Options;
        Assert.Empty(options.Components);
        Assert.Equal([new HelpdeskClassificationOption(medium, "Media", "Molesta, pero se puede seguir.")], options.Priorities);
    }

    [Fact]
    public async Task With_jira_down_the_options_cannot_be_read()
    {
        using var jira = Simulated();
        jira.AddComponent("Formularios");
        jira.AddPriority("Alta");
        jira.Down = true;

        Assert.IsType<HelpdeskClassificationOptionsResult.Unavailable>(await Against(jira).ListClassificationOptionsAsync(HelpdeskRequestType.Problem, Ct));
    }

    [Theory]
    [InlineData(HelpdeskRequestType.Problem, "10001")]
    [InlineData(HelpdeskRequestType.Improvement, "10002")]
    public async Task The_options_come_by_pages_from_the_creation_metadata_of_the_type_and_each_priority_by_its_id_within_the_scopes_of_the_token(
        HelpdeskRequestType type, string issueTypeId)
    {
        var metadata = $"/rest/api/3/issue/createmeta/SOP/issuetypes/{issueTypeId}";
        using var handler = new FakeJira(request => request.RequestUri!.PathAndQuery switch
        {
            var path when path == metadata + "?startAt=0&maxResults=100" => Json(HttpStatusCode.OK, FieldsPage(0, 5,
                FieldJson("issuetype", """[{"id":"10001","name":"Error","description":"Algo no anda."}]"""),
                FieldJson("summary"),
                FieldJson("components",
                    """[{"self":"https://x","id":"10100","name":"Formularios","description":"Los formularios."},{"self":"https://x","id":"10101","name":"Ingreso"}]"""))),
            var path when path == metadata + "?startAt=3&maxResults=100" => Json(HttpStatusCode.OK, FieldsPage(3, 5,
                FieldJson("priority", """[{"self":"https://x","iconUrl":"https://x","name":"Alta","id":"2"},{"self":"https://x","iconUrl":"https://x","name":"Baja","id":"4"}]"""),
                FieldJson("labels"))),
            "/rest/api/3/priority/2" => Json(HttpStatusCode.OK,
                """{"self":"https://x","statusColor":"#f15C75","description":"Una tarea principal no anda.","iconUrl":"https://x","name":"Alta","id":"2"}"""),
            "/rest/api/3/priority/4" => Json(HttpStatusCode.OK, """{"self":"https://x","statusColor":"#707070","iconUrl":"https://x","name":"Baja","id":"4"}"""),
            // The token of the support has only read:jira-work and write:jira-work: searching the priorities, or reading their
            // scheme, is refused for its scope (AB-263).
            _ => Json(HttpStatusCode.Unauthorized, """{"code":401,"message":"Unauthorized; scope does not match"}"""),
        });

        var result = await Create(handler).ListClassificationOptionsAsync(type, Ct);

        var options = Assert.IsType<HelpdeskClassificationOptionsResult.Listed>(result).Options;
        Assert.Equal(
            [new HelpdeskClassificationOption("10100", "Formularios", "Los formularios."), new HelpdeskClassificationOption("10101", "Ingreso", "")],
            options.Components);
        Assert.Equal(
            [new HelpdeskClassificationOption("2", "Alta", "Una tarea principal no anda."), new HelpdeskClassificationOption("4", "Baja", "")],
            options.Priorities);
        Assert.Equal(
            [metadata + "?startAt=0&maxResults=100", metadata + "?startAt=3&maxResults=100", "/rest/api/3/priority/2", "/rest/api/3/priority/4"],
            handler.Requests.Select(request => request.Uri.PathAndQuery));
        Assert.All(handler.Requests, request => AssertCall(request, HttpMethod.Get, request.Uri.AbsolutePath));
    }

    [Fact]
    public async Task A_field_that_is_not_on_the_creation_screen_leaves_its_list_empty()
    {
        using var handler = new FakeJira(_ => Json(HttpStatusCode.OK,
            FieldsPage(0, 2, FieldJson("summary"), FieldJson("components", """[{"id":"10100","name":"Formularios","description":"Los formularios."}]"""))));

        var result = await Create(handler).ListClassificationOptionsAsync(HelpdeskRequestType.Problem, Ct);

        var options = Assert.IsType<HelpdeskClassificationOptionsResult.Listed>(result).Options;
        Assert.Equal([new HelpdeskClassificationOption("10100", "Formularios", "Los formularios.")], options.Components);
        Assert.Empty(options.Priorities);
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("/rest/api/3/issue/createmeta/SOP/issuetypes/10001", HttpStatusCode.NotFound, "refused")]
    [InlineData("/rest/api/3/issue/createmeta/SOP/issuetypes/10001", HttpStatusCode.Unauthorized, "refused")]
    [InlineData("/rest/api/3/issue/createmeta/SOP/issuetypes/10001", HttpStatusCode.TooManyRequests, "unavailable")]
    [InlineData("/rest/api/3/issue/createmeta/SOP/issuetypes/10001", HttpStatusCode.ServiceUnavailable, "unavailable")]
    [InlineData("/rest/api/3/priority/2", HttpStatusCode.Forbidden, "refused")]
    [InlineData("/rest/api/3/priority/2", HttpStatusCode.NotFound, "refused")]
    [InlineData("/rest/api/3/priority/2", HttpStatusCode.RequestTimeout, "unavailable")]
    [InlineData("/rest/api/3/priority/2", HttpStatusCode.InternalServerError, "unavailable")]
    public async Task A_failing_call_leaves_the_options_unread_refused_for_good_by_another_4xx_or_unavailable_while_it_may_pass(
        string failingPath, HttpStatusCode status, string expected)
    {
        using var handler = new FakeJira(request => request.RequestUri!.AbsolutePath == failingPath
            ? Json(status, "{}")
            : request.RequestUri.AbsolutePath == "/rest/api/3/priority/2"
                ? Json(HttpStatusCode.OK, """{"id":"2","name":"Alta","description":"Una tarea principal no anda."}""")
                : Json(HttpStatusCode.OK, FieldsPage(0, 2,
                    FieldJson("components", """[{"id":"10100","name":"Formularios"}]"""), FieldJson("priority", """[{"id":"2","name":"Alta"}]"""))));

        var result = await Create(handler).ListClassificationOptionsAsync(HelpdeskRequestType.Problem, Ct);

        if (expected == "refused") Assert.Equal((int)status, Assert.IsType<HelpdeskClassificationOptionsResult.Refused>(result).StatusCode);
        else Assert.IsType<HelpdeskClassificationOptionsResult.Unavailable>(result);
    }

    [Theory]
    [InlineData("components", """[{"id":"10100","name":"  "}]""")]
    [InlineData("components", """[{"name":"Formularios"}]""")]
    [InlineData("priority", """[{"id":"2"}]""")]
    public async Task An_option_without_its_id_or_its_name_refuses_the_options_for_good(string field, string allowedValues)
    {
        using var handler = new FakeJira(request => request.RequestUri!.AbsolutePath == "/rest/api/3/priority/2"
            ? Json(HttpStatusCode.OK, """{"id":"2","name":"Alta"}""")
            : Json(HttpStatusCode.OK, FieldsPage(0, 1, FieldJson(field, allowedValues))));

        var result = await Create(handler).ListClassificationOptionsAsync(HelpdeskRequestType.Problem, Ct);

        Assert.Null(Assert.IsType<HelpdeskClassificationOptionsResult.Refused>(result).StatusCode);
    }

    [Fact]
    public async Task A_classified_ticket_is_created_with_its_component_and_its_priority()
    {
        using var jira = Simulated();
        var forms = jira.AddComponent("Formularios");
        var high = jira.AddPriority("Alta");
        var draft = Draft(HelpdeskRequestType.Problem) with { Classification = AssistantChoice(forms, high) };

        var created = Assert.IsType<HelpdeskTicketCreateResult.Created>(await Against(jira).CreateAsync(draft, Ct));

        var issue = Assert.Single(jira.Issues);
        Assert.Equal(created.Key, issue.Key);
        Assert.Equal([forms], issue.ComponentIds);
        Assert.Equal(high, issue.PriorityId);
        Assert.Contains("Clasificación: De la IA: Formularios · Alta. Falla al guardar un formulario.", issue.Description, StringComparison.Ordinal);
    }

    [Fact]
    public async Task When_jira_refuses_the_classification_fields_nothing_is_created_and_the_ticket_goes_without_them()
    {
        using var jira = Simulated();
        var draft = Draft(HelpdeskRequestType.Improvement) with { Classification = AssistantChoice(jira.AddComponent("Formularios"), jira.AddPriority("Alta")) };
        jira.RejectClassificationFields = true;
        var client = Against(jira);

        Assert.IsType<HelpdeskTicketCreateResult.ClassificationRejected>(await client.CreateAsync(draft, Ct));
        Assert.Empty(jira.Issues);

        var retried = await client.CreateAsync(
            draft with { Classification = new HelpdeskTicketClassification.Unclassified(HelpdeskUnclassifiedReason.JiraRejected) }, Ct);

        Assert.IsType<HelpdeskTicketCreateResult.Created>(retried);
        var issue = Assert.Single(jira.Issues);
        Assert.Empty(issue.ComponentIds);
        Assert.Null(issue.PriorityId);
        Assert.Contains("Clasificación: Sin clasificar: Jira no aceptó el componente o la prioridad que eligió la IA.", issue.Description,
            StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(400, """{"components":"Component with id '10100' does not exist."}""", true, true, "classification")]
    [InlineData(400, """{"priority":"The priority selected is invalid."}""", true, true, "classification")]
    [InlineData(400, """{"components":"Field 'components' cannot be set.","priority":"Field 'priority' cannot be set."}""", true, true, "classification")]
    [InlineData(400, """{"priority":"Field 'priority' cannot be set."}""", false, true, "classification")]
    [InlineData(400, """{"priority":"Priority is required."}""", true, false, "rejected")]
    [InlineData(400, """{"components":"Component is not valid.","summary":"Summary is required."}""", true, true, "rejected")]
    [InlineData(400, """{}""", true, true, "rejected")]
    [InlineData(400, """{"components":"Component is not valid."}""", false, false, "rejected")]
    [InlineData(403, """{"components":"Component is not valid."}""", true, true, "rejected")]
    public async Task Only_a_400_that_names_just_the_classification_fields_it_sent_rejects_the_classification(
        int status, string errors, bool withComponent, bool withPriority, string expected)
    {
        using var handler = new FakeJira(_ => Json((HttpStatusCode)status, $$"""{"errorMessages":[],"errors":{{errors}}}"""));
        var draft = Draft(HelpdeskRequestType.Problem) with
        {
            Classification = new HelpdeskTicketClassification.Classified(
                withComponent ? new HelpdeskClassificationChoice("10100", "Formularios") : null,
                withPriority ? new HelpdeskClassificationChoice("2", "Alta") : null,
                "Falla al guardar un formulario."),
        };

        var result = await Create(handler).CreateAsync(draft, Ct);

        HelpdeskTicketCreateResult wanted = expected == "classification"
            ? new HelpdeskTicketCreateResult.ClassificationRejected()
            : new HelpdeskTicketCreateResult.Rejected(status);
        Assert.Equal(wanted, result);
        using var body = JsonDocument.Parse(Assert.Single(handler.Requests).Body);
        var fields = body.RootElement.GetProperty("fields");
        Assert.Equal(withComponent, fields.TryGetProperty("components", out var components));
        if (withComponent) Assert.Equal(["10100"], components.EnumerateArray().Select(component => component.GetProperty("id").GetString()));
        Assert.Equal(withPriority, fields.TryGetProperty("priority", out var priority));
        if (withPriority) Assert.Equal("2", priority.GetProperty("id").GetString());
    }

    [Theory]
    [InlineData(true, true, "Falla al guardar un formulario.", "De la IA: Formularios · Alta. Falla al guardar un formulario.")]
    [InlineData(false, true, "Ningún componente encaja.", "De la IA: sin componente · Alta. Ningún componente encaja.")]
    [InlineData(true, false, "Falla al guardar\r\nun formulario.", "De la IA: Formularios · sin prioridad. Falla al guardar un formulario.")]
    public void The_header_ends_with_what_the_assistant_chose_and_why_in_one_line(bool withComponent, bool withPriority, string reason, string line)
    {
        var draft = Draft(HelpdeskRequestType.Problem) with
        {
            Classification = new HelpdeskTicketClassification.Classified(
                withComponent ? new HelpdeskClassificationChoice("10100", "Formularios") : null,
                withPriority ? new HelpdeskClassificationChoice("2", "Alta") : null,
                reason),
        };

        Assert.Equal(HeaderWith("Clasificación: " + line), TextOf(JiraDocument.Of(draft)));
    }

    [Theory]
    [InlineData(HelpdeskUnclassifiedReason.NoAssistant, "la IA de la app no está disponible.")]
    [InlineData(HelpdeskUnclassifiedReason.NoOptions, "el proyecto no tiene componentes ni prioridades.")]
    [InlineData(HelpdeskUnclassifiedReason.AssistantFailed, "la IA no pudo clasificarlo.")]
    [InlineData(HelpdeskUnclassifiedReason.TimedOut, "la IA no contestó en el minuto de espera.")]
    [InlineData(HelpdeskUnclassifiedReason.JiraRejected, "Jira no aceptó el componente o la prioridad que eligió la IA.")]
    [InlineData(HelpdeskUnclassifiedReason.OptionsUnavailable, "no se pudieron leer los componentes y las prioridades de Jira.")]
    [InlineData(HelpdeskUnclassifiedReason.OptionsTooLong, "las opciones de Jira no entran en lo que lee la IA.")]
    [InlineData(HelpdeskUnclassifiedReason.NoRequester, "es un pedido «Sistema», y la IA sólo clasifica los de una persona.")]
    public void The_header_ends_with_why_the_ticket_goes_unclassified(HelpdeskUnclassifiedReason reason, string why)
    {
        var draft = Draft(HelpdeskRequestType.Problem) with { Classification = new HelpdeskTicketClassification.Unclassified(reason) };

        Assert.Equal(HeaderWith("Clasificación: Sin clasificar: " + why), TextOf(JiraDocument.Of(draft)));
    }

    [Fact]
    public void A_system_request_says_the_system_asked_and_carries_no_screen_like_one_from_whatsapp()
    {
        var draft = Draft(HelpdeskRequestType.Problem) with
        {
            Header = new HelpdeskTicketHeader("", "", "", "", "1.4.0+abc123", "0af7651916cd43dd8448eb211c80319c", HelpdeskRequestOrigin.System),
        };

        Assert.Equal("Pidió: Sistema\nVersión: 1.4.0+abc123\nÚltimo error: 0af7651916cd43dd8448eb211c80319c\n\nAl guardar sale un error.\nPasa siempre.",
            TextOf(JiraDocument.Of(draft)));
    }

    private static string HeaderWith(string classificationLine) =>
        "Pidió: Ana Gómez (ana@example.com)\nPantalla: Formularios (/forms/42)\nVersión: 1.4.0+abc123\nÚltimo error: 0af7651916cd43dd8448eb211c80319c\n"
        + classificationLine + "\n\nAl guardar sale un error.\nPasa siempre.";

    private static string TextOf(JsonObject document)
    {
        using var parsed = JsonDocument.Parse(document.ToJsonString());
        return JiraDocument.TextOf(parsed.RootElement);
    }

    private static HelpdeskTicketClassification.Classified AssistantChoice(string componentId, string priorityId) => new(
        new HelpdeskClassificationChoice(componentId, "Formularios"),
        new HelpdeskClassificationChoice(priorityId, "Alta"),
        "Falla al guardar un formulario.");

    // A page of the creation metadata of an issue type, as Jira gives it: the fields of the screen from startAt, of total.
    private static string FieldsPage(int startAt, int total, params string[] fields) =>
        $$"""{"startAt":{{startAt.ToString(CultureInfo.InvariantCulture)}},"maxResults":{{fields.Length.ToString(CultureInfo.InvariantCulture)}},"total":{{total.ToString(CultureInfo.InvariantCulture)}},"fields":[{{string.Join(',', fields)}}]}""";

    // A field of the creation screen, with the values it takes (a JSON array) when it has a list of them.
    private static string FieldJson(string fieldId, string? allowedValues = null) =>
        $$"""{"required":false,"name":"{{fieldId}}","fieldId":"{{fieldId}}","key":"{{fieldId}}","hasDefaultValue":false,"operations":["set"]"""
        + (allowedValues is null ? "}" : $$""","allowedValues":{{allowedValues}}}""");

    private static SimulatedJira Simulated() => new(TimeProvider.System, Email, Token);

    private static JiraHelpdeskTicketClient Against(SimulatedJira jira) =>
        new(new HttpClient(jira, disposeHandler: false), Microsoft.Extensions.Options.Options.Create(Options), TimeProvider.System);

    private static readonly Func<IHelpdeskTicketClient, Task<object>>[] ConversationOperations =
    [
        async client => await client.ListChangedAsync("cliente-pruebas", 5, Ct),
        async client => await client.ListCustomerCommentsAsync("SOP-7", Ct),
        async client => await client.FindCommentAsync("SOP-7", "respuesta-abc", Ct),
        async client => await client.CommentAsync("SOP-7", new HelpdeskCommentDraft("Ana", "Hola", "respuesta-abc"), Ct),
        async client => await client.CheckTicketAsync("SOP-7", Ct),
        async client => await client.ListClassificationOptionsAsync(HelpdeskRequestType.Problem, Ct),
    ];

    private static string ConversationKind(object result) => result switch
    {
        HelpdeskTicketChangesResult.Uncertain or HelpdeskCustomerCommentsResult.Uncertain or HelpdeskCommentFindResult.Uncertain
            or HelpdeskCommentCreateResult.Uncertain or HelpdeskTicketPresenceResult.Unavailable
            or HelpdeskClassificationOptionsResult.Unavailable => "uncertain",
        HelpdeskTicketChangesResult.Rejected or HelpdeskCustomerCommentsResult.Rejected or HelpdeskCommentCreateResult.Rejected
            or HelpdeskClassificationOptionsResult.Refused => "rejected",
        _ => "success",
    };

    private static string ConversationBody(HttpRequestMessage request) =>
        request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.EndsWith("/comment", StringComparison.Ordinal)
            ? """{"id":"10555"}"""
            : request.Method == HttpMethod.Post
                ? ChangesBody(("SOP-7", "new"))
                : request.RequestUri!.Query == "?fields=status"
                    ? """{"key":"SOP-7","fields":{"status":{"statusCategory":{"key":"new"}}}}"""
                    : $$"""{"startAt":0,"maxResults":100,"total":1,"comments":[{{CommentJson("1", "#cliente nota interna", "2026-12-02T10:00:00.000+0000")}}]}""";

    private static string NotLast(string body, string token) =>
        body.Replace("\"isLast\":true", $"\"isLast\":false,\"nextPageToken\":\"{token}\"", StringComparison.Ordinal);

    private static string ChangesBody(params (string Key, string Category)[] tickets) =>
        "{\"issues\":[" + string.Join(',', tickets.Select(ticket =>
            "{\"id\":\"1\",\"key\":\"" + ticket.Key + "\",\"fields\":{\"status\":{\"name\":\"X\",\"statusCategory\":{\"key\":\"" + ticket.Category + "\"}}}}"))
        + "],\"isLast\":true}";

    private static string CommentPage(int startAt, int total, params string[] ids)
    {
        var comments = string.Join(',', ids.Select(id => CommentJson(id, "nota", "2026-12-02T10:00:00.000+0000")));
        return $$"""{"startAt":{{startAt}},"maxResults":100,"total":{{total}},"comments":[{{comments}}]}""";
    }

    private static string CommentJson(string id, string text, string created) => JsonSerializer.Serialize(new
    {
        id,
        created,
        body = new
        {
            type = "doc",
            version = 1,
            content = text.Split('\n').Select(line => new { type = "paragraph", content = new[] { new { type = "text", text = line } } }).ToArray(),
        },
    });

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

    private static JiraHelpdeskTicketClient Create(HttpMessageHandler handler, TimeProvider? time = null) =>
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
