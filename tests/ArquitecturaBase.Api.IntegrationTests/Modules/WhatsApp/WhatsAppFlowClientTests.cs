using System.Net;
using System.Text.Json.Nodes;
using System.Web;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.ValueObjects;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

public sealed class WhatsAppFlowClientTests
{
    [Theory]
    [InlineData("222", "111", "v25.0", true)]
    [InlineData("999", "111", "v25.0", false)]
    [InlineData("222", "999", "v25.0", false)]
    [InlineData("222", "111", "v26.0", false)]
    public async Task Legacy_account_fingerprint_survives_token_rotation_but_never_crosses_account_identity(
        string wabaId, string phoneId, string graphVersion, bool expected)
    {
        const string json = "{\"version\":\"7.3\"}";
        using var handler = new StubFlowHttpHandler(request =>
        {
            if (request.RequestUri!.Host == "mmg.whatsapp.net")
            {
                Assert.Null(request.Headers.Authorization);
                return new(HttpStatusCode.OK) { Content = new StringContent(json) };
            }
            Assert.Equal("rotated-test-token", request.Headers.Authorization?.Parameter);
            var content = request.RequestUri.Query.Contains("preview", StringComparison.Ordinal)
                ? "{\"id\":\"333\",\"preview\":{\"preview_url\":\"https://business.facebook.com/wa/manage/flows/333/preview/?token=private\",\"expires_at\":\"2026-10-12T13:00:00+0000\"}}"
                : request.RequestUri.AbsolutePath == "/v25.0/111"
                ? "{\"id\":\"111\",\"health_status\":{\"can_send_message\":\"AVAILABLE\"}}"
                : request.RequestUri.AbsolutePath.EndsWith("/assets", StringComparison.Ordinal)
                ? "{\"data\":[{\"name\":\"flow.json\",\"asset_type\":\"FLOW_JSON\",\"download_url\":\"https://mmg.whatsapp.net/flow.json\"}]}"
                : "{\"id\":\"333\",\"name\":\"technical_name\",\"status\":\"PUBLISHED\",\"json_version\":\"7.3\",\"validation_errors\":[],\"whatsapp_business_account\":{\"id\":\"222\"},\"health_status\":{\"can_send_message\":\"AVAILABLE\"}}";
            return new(HttpStatusCode.OK) { Content = new StringContent(content) };
        });
        using var http = new HttpClient(handler) { BaseAddress = WhatsAppCloudClient.GraphApiAddress };
        var settings = new WhatsAppOptions { WabaId = "222", PhoneNumberId = "111", AccessToken = "rotated-test-token" };
        var provider = new WhatsAppFlowClient(http, Options.Create(settings), new WhatsAppHealth());
        var legacyHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes("222\n111\nv25.0\nold-test-token")));
        var account = new WhatsAppFlowAccountContext(wabaId, phoneId, graphVersion, legacyHash);
        var assetHash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)));

        var verification = await provider.VerifyAsync(account, "333", "technical_name", assetHash, TestContext.Current.CancellationToken);
        var preview = await provider.GetPreviewAsync(account, "333", new("FORM", []), TestContext.Current.CancellationToken);

        Assert.Equal(expected, verification.Published);
        Assert.Equal(expected, verification.AssetAndOwnerMatch);
        Assert.Equal(expected, verification.Validated);
        Assert.Equal(expected, verification.Healthy);
        Assert.Equal(expected, preview.IsSuccess);
        if (!expected) Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Phone_membership_lookup_distinguishes_provider_unavailability_from_a_confirmed_mismatch()
    {
        using var unavailable = new StubFlowHttpHandler(_ => new(HttpStatusCode.ServiceUnavailable)
        { Content = new StringContent("{}") });
        using var unavailableHttp = new HttpClient(unavailable) { BaseAddress = WhatsAppCloudClient.GraphApiAddress };
        var unavailableResult = await new WhatsAppFlowClient(unavailableHttp, Options.Create(Settings()), new WhatsAppHealth())
            .VerifyPhoneAsync("222", "111", TestContext.Current.CancellationToken);
        Assert.True(unavailableResult.IsFailure);

        using var confirmed = new StubFlowHttpHandler(_ => new(HttpStatusCode.OK)
        { Content = new StringContent("{\"data\":[{\"id\":\"999\"}]}") });
        using var confirmedHttp = new HttpClient(confirmed) { BaseAddress = WhatsAppCloudClient.GraphApiAddress };
        var confirmedResult = await new WhatsAppFlowClient(confirmedHttp, Options.Create(Settings()), new WhatsAppHealth())
            .VerifyPhoneAsync("222", "111", TestContext.Current.CancellationToken);
        Assert.True(confirmedResult.IsSuccess);
        Assert.False(confirmedResult.Value);
    }

    [Fact]
    public async Task Flow_message_uses_the_verified_account_and_expected_interactive_payload()
    {
        using var handler = new StubFlowHttpHandler(_ => new(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"messages\":[{\"id\":\"wamid.flow\"}]}")
        });
        using var http = new HttpClient(handler) { BaseAddress = WhatsAppCloudClient.GraphApiAddress };
        var settings = Settings();
        var account = Account(settings);
        var recipient = PhoneNumber.Create("+5491123456789").Value;
        var message = new WhatsAppFlowMessageResponse(recipient, "Completá el formulario", "Enviar", "333",
            "private-flow-token", "FORM_SCREEN", account);
        var result = await new WhatsAppCloudClient(http, Options.Create(settings)).SendAsync(message, TestContext.Current.CancellationToken);

        Assert.True(result.IsSent);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("/v25.0/111/messages", request.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer", request.Headers.Authorization!.Scheme);
        using var body = System.Text.Json.JsonDocument.Parse(Assert.Single(handler.Bodies));
        var payload = body.RootElement.GetProperty("interactive");
        Assert.Equal("flow", payload.GetProperty("type").GetString());
        var parameters = payload.GetProperty("action").GetProperty("parameters");
        Assert.Equal("333", parameters.GetProperty("flow_id").GetString());
        Assert.Equal("private-flow-token", parameters.GetProperty("flow_token").GetString());
        Assert.Equal("Enviar", parameters.GetProperty("flow_cta").GetString());
        Assert.Equal("FORM_SCREEN", parameters.GetProperty("flow_action_payload").GetProperty("screen").GetString());
    }

    [Fact]
    public async Task Successful_upload_keeps_validation_pointers_but_discards_private_provider_messages()
    {
        using var handler = new StubFlowHttpHandler(_ => new(HttpStatusCode.OK) { Content = new StringContent(
            "{\"success\":true,\"validation_errors\":[{\"message\":\"PRIVATE_PROVIDER_TEXT\",\"pointers\":[{\"path\":\"screens[0].layout.children[0].children[2].data-source[1].title\"}]}]}") });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        var settings = Settings(); var provider = new WhatsAppFlowClient(http, Options.Create(settings), new WhatsAppHealth());
        var result = await provider.UploadAsync(Account(settings), "333", "{\"private\":true}", TestContext.Current.CancellationToken);
        Assert.True(result.Success); Assert.False(result.Uncertain);
        var issue = Assert.Single(result.ValidationErrors); Assert.Equal(2, issue.FieldIndex); Assert.Equal(1, issue.ChoiceIndex);
        Assert.DoesNotContain("PRIVATE_PROVIDER_TEXT", result.ToString(), StringComparison.Ordinal);
        Assert.Equal("/v25.0/333/assets", Assert.Single(handler.Requests).RequestUri!.AbsolutePath);
    }
    [Theory]
    [InlineData("screens[0].layout.children[0].children[0]['max-chars']", 0, null, "max-chars")]
    [InlineData("screens[0].layout.children[0].children[1]['max-length']", 1, null, "max-length")]
    [InlineData("screens[0].layout.children[0].children[2]['max-chars']", 2, null, "max-chars")]
    [InlineData("screens[0].layout.children[0].children[2]['data-source'][1]['title']", 2, 1, "title")]
    [InlineData("screens[0].layout.children[0].children[2].data-source[1].title", 2, 1, "title")]
    [InlineData("screens[1].layout.children[0].children[2]['max-chars']", 2, null, "max-chars")]
    [InlineData("screens[0].layout.children[0].children[2]['PRIVATE_PROPERTY']", null, null, "channel")]
    public async Task Provider_bracket_paths_preserve_safe_field_and_choice_indices_without_private_messages(
        string path, int? fieldIndex, int? choiceIndex, string property)
    {
        var body = System.Text.Json.JsonSerializer.Serialize(new
        {
            success = true,
            validation_errors = new[] { new { message = "PRIVATE_PROVIDER_TEXT", pointers = new[] { new { path } } } },
        });
        using var handler = new StubFlowHttpHandler(_ => new(HttpStatusCode.OK) { Content = new StringContent(body) });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        var settings = Settings(); var provider = new WhatsAppFlowClient(http, Options.Create(settings), new WhatsAppHealth());
        var result = await provider.UploadAsync(Account(settings), "333", "{}", TestContext.Current.CancellationToken);
        var issue = Assert.Single(result.ValidationErrors);
        Assert.Equal(fieldIndex, issue.FieldIndex); Assert.Equal(choiceIndex, issue.ChoiceIndex); Assert.Equal(property, issue.Property);
        Assert.DoesNotContain("PRIVATE_PROVIDER_TEXT", result.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("PRIVATE_PROPERTY", result.ToString(), StringComparison.Ordinal);
        Assert.Single(handler.Requests);
    }
    [Fact]
    public async Task Create_success_without_id_and_gateway_failure_are_uncertain_single_attempts()
    {
        foreach (var response in new[] { HttpStatusCode.OK, HttpStatusCode.BadGateway })
        {
            using var handler = new StubFlowHttpHandler(_ => new(response) { Content = new StringContent("{\"success\":true}") });
            using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
            var settings = Settings(); var provider = new WhatsAppFlowClient(http, Options.Create(settings), new WhatsAppHealth());
            var result = await provider.CreateAsync(Account(settings), "form_operation_es", TestContext.Current.CancellationToken);
            Assert.True(result.Uncertain); Assert.Null(result.MetaFlowId); Assert.Single(handler.Requests);
        }
    }
    // H9: what Meta answers about the token reaches /health from every client: a 401 is the token and a 403 a permission, and a
    // call that works again clears it.
    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "InvalidToken")]
    [InlineData(HttpStatusCode.Forbidden, "MissingPermission")]
    public async Task A_refused_token_reaches_health_and_a_call_that_works_clears_it(HttpStatusCode status, string expected)
    {
        var refuse = true;
        using var handler = new StubFlowHttpHandler(_ => refuse ? new HttpResponseMessage(status)
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"data":[{"id":"111"}]}""") });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        var health = new WhatsAppHealth();
        var provider = new WhatsAppFlowClient(http, Options.Create(Settings()), health);

        Assert.True((await provider.VerifyPhoneAsync("222", "111", TestContext.Current.CancellationToken)).IsFailure);
        Assert.Equal(expected, health.TokenProblem?.ToString());
        refuse = false;
        Assert.True((await provider.VerifyPhoneAsync("222", "111", TestContext.Current.CancellationToken)).Value);
        Assert.Null(health.TokenProblem);
    }

    [Fact]
    public async Task An_open_circuit_is_a_pre_effect_retryable_failure()
    {
        using var handler = new StubFlowHttpHandler(_ => throw new Polly.CircuitBreaker.BrokenCircuitException("The circuit is open."));
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        var settings = Settings();

        var result = await new WhatsAppFlowClient(http, Options.Create(settings), new WhatsAppHealth())
            .CreateAsync(Account(settings), "form_operation_es", TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.False(result.Uncertain);
        Assert.Equal(FlowErrors.AccountUnavailable.Code, result.FailureCode);
        Assert.Single(handler.Requests);
    }
    [Fact]
    public async Task Official_preview_preserves_the_exact_expiry_and_rejects_an_arbitrary_origin()
    {
        foreach (var origin in new[] { "https://business.facebook.com/wa/manage/flows/333/preview/?token=private", "https://evil.example/preview?token=private" })
        {
            using var handler = new StubFlowHttpHandler(_ => new(HttpStatusCode.OK) { Content = new StringContent(
                "{\"id\":\"333\",\"preview\":{\"preview_url\":\"" + origin + "\",\"expires_at\":\"2026-10-11T13:00:00+0000\"}}") });
            using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
            var settings = Settings(); var provider = new WhatsAppFlowClient(http, Options.Create(settings), new WhatsAppHealth());
            var result = await provider.GetPreviewAsync(Account(settings), "333", new("FORM", []), TestContext.Current.CancellationToken);
            Assert.Equal(origin.StartsWith("https://business.facebook.com/", StringComparison.Ordinal), result.IsSuccess);
            Assert.Contains("invalidate(false)", Assert.Single(handler.Requests).RequestUri!.ToString(), StringComparison.Ordinal);
            if (result.IsSuccess)
            {
                Assert.Equal(new DateTime(2026, 10, 11, 13, 0, 0, DateTimeKind.Utc), result.Value.ExpiresAtUtc);
                Assert.DoesNotContain("token=private", result.Value.ToString(), StringComparison.Ordinal);
            }
        }
    }
    [Fact]
    public async Task Unknown_creation_reads_account_candidates_without_adopting_or_recreating_them()
    {
        using var handler = new StubFlowHttpHandler(_ => new(HttpStatusCode.OK) { Content = new StringContent("{\"data\":[{\"id\":\"333\",\"name\":\"technical_name\"},{\"id\":\"444\",\"name\":\"technical_name\"}]}") });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        var settings = Settings(); var provider = new WhatsAppFlowClient(http, Options.Create(settings), new WhatsAppHealth());
        var result = await provider.InspectUnknownCreationAsync(Account(settings), "technical_name", TestContext.Current.CancellationToken);
        Assert.Equal(2, result.CreationCandidateCount); Assert.False(result.Published); Assert.False(result.AssetAndOwnerMatch);
        Assert.Equal(HttpMethod.Get, Assert.Single(handler.Requests).Method);
    }
    [Theory]
    [InlineData("222", "https://scontent.xx.fbcdn.net/flow.json", true)]
    [InlineData("222", "https://mmg.whatsapp.net/flow.json", true)]
    [InlineData("999", "https://scontent.xx.fbcdn.net/flow.json", false)]
    [InlineData("222", "https://evil.example/flow.json", false)]
    [InlineData("222", "https://other.whatsapp.net/flow.json", false)]
    [InlineData("222", "https://mmg.whatsapp.net.evil.example/flow.json", false)]
    [InlineData("222", "http://mmg.whatsapp.net/flow.json", false)]
    [InlineData("222", "https://mmg.whatsapp.net:444/flow.json", false)]
    [InlineData("222", "https://private@mmg.whatsapp.net/flow.json", false)]
    public async Task Verification_requires_the_expected_owner_and_exact_asset_and_never_sends_the_bearer_to_the_asset_host(string owner, string assetUrl, bool expected)
    {
        const string json = "{\"version\":\"7.3\"}";
        using var handler = new StubFlowHttpHandler(request =>
        {
            if (request.RequestUri!.Host != "graph.facebook.com")
            {
                Assert.Null(request.Headers.Authorization); return new(HttpStatusCode.OK) { Content = new StringContent(json) };
            }
            var content = request.RequestUri.AbsolutePath == "/v25.0/111"
                ? "{\"id\":\"111\",\"health_status\":{\"can_send_message\":\"AVAILABLE\"}}"
                : request.RequestUri.AbsolutePath.EndsWith("/assets", StringComparison.Ordinal)
                ? "{\"data\":[{\"name\":\"flow.json\",\"asset_type\":\"FLOW_JSON\",\"download_url\":\"" + assetUrl + "\"}]}"
                : "{\"id\":\"333\",\"name\":\"technical_name\",\"status\":\"PUBLISHED\",\"json_version\":\"7.3\",\"validation_errors\":[],\"whatsapp_business_account\":{\"id\":\"" + owner + "\"},\"health_status\":{\"can_send_message\":\"AVAILABLE\"}}";
            Assert.NotNull(request.Headers.Authorization); return new(HttpStatusCode.OK) { Content = new StringContent(content) };
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        var settings = Settings(); var provider = new WhatsAppFlowClient(http, Options.Create(settings), new WhatsAppHealth());
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)));
        var result = await provider.VerifyAsync(Account(settings), "333", "technical_name", hash, TestContext.Current.CancellationToken);
        Assert.Equal(expected, result.AssetAndOwnerMatch);
        Assert.DoesNotContain(handler.Requests, request => request.RequestUri!.Host == "evil.example");
    }
    [Theory]
    [InlineData("AVAILABLE", "AVAILABLE", "111", true)]
    [InlineData("BLOCKED", "AVAILABLE", "111", false)]
    [InlineData("AVAILABLE", "LIMITED", "111", true)]
    [InlineData("LIMITED", "AVAILABLE", "111", false)]
    [InlineData("AVAILABLE", "BLOCKED", "111", false)]
    [InlineData(null, "AVAILABLE", "111", false)]
    [InlineData("AVAILABLE", null, "111", false)]
    [InlineData("AVAILABLE", "AVAILABLE", "999", false)]
    public async Task Verification_reads_flow_and_exact_phone_health_without_unsupported_field_parameters(
        string? flowHealth, string? phoneHealth, string phoneId, bool healthy)
    {
        const string json = "{\"version\":\"7.3\"}";
        using var handler = new StubFlowHttpHandler(request =>
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            if (request.RequestUri!.Host == "mmg.whatsapp.net")
            {
                Assert.Null(request.Headers.Authorization);
                return new(HttpStatusCode.OK) { Content = new StringContent(json) };
            }
            Assert.NotNull(request.Headers.Authorization);
            var fields = Uri.UnescapeDataString(request.RequestUri.Query);
            Assert.DoesNotContain("phone_number(", fields, StringComparison.Ordinal);
            var content = request.RequestUri.AbsolutePath switch
            {
                "/v25.0/333" => System.Text.Json.JsonSerializer.Serialize(new
                {
                    id = "333", name = "technical_name", status = "DRAFT", json_version = "7.3",
                    validation_errors = Array.Empty<object>(), whatsapp_business_account = new { id = "222" },
                    health_status = new { can_send_message = flowHealth },
                }),
                "/v25.0/111" => System.Text.Json.JsonSerializer.Serialize(new
                {
                    id = phoneId, health_status = new { can_send_message = phoneHealth },
                }),
                "/v25.0/333/assets" => "{\"data\":[{\"name\":\"flow.json\",\"asset_type\":\"FLOW_JSON\",\"download_url\":\"https://mmg.whatsapp.net/flow.json\"}]}",
                _ => throw new InvalidOperationException("Unexpected verification request."),
            };
            return new(HttpStatusCode.OK) { Content = new StringContent(content) };
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        var settings = Settings(); var provider = new WhatsAppFlowClient(http, Options.Create(settings), new WhatsAppHealth());
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(json)));
        var result = await provider.VerifyAsync(Account(settings), "333", "technical_name", hash, TestContext.Current.CancellationToken);
        Assert.True(result.Draft); Assert.False(result.Published); Assert.True(result.Validated);
        Assert.True(result.AssetAndOwnerMatch); Assert.Equal(healthy, result.Healthy);
        Assert.Single(handler.Requests, request => request.RequestUri!.AbsolutePath == "/v25.0/111");
    }
    [Theory]
    [InlineData("wrong-hash")]
    [InlineData("redirect")]
    [InlineData("oversized")]
    [InlineData("duplicate")]
    public async Task Verification_rejects_wrong_bytes_redirects_oversized_bodies_and_ambiguous_assets(string scenario)
    {
        const string json = "{\"version\":\"7.3\"}";
        const string asset = "{\"name\":\"flow.json\",\"asset_type\":\"FLOW_JSON\",\"download_url\":\"https://mmg.whatsapp.net/flow.json\"}";
        using var handler = new StubFlowHttpHandler(request =>
        {
            if (request.RequestUri!.Host == "mmg.whatsapp.net")
            {
                Assert.Null(request.Headers.Authorization);
                if (scenario == "redirect")
                {
                    var redirect = new HttpResponseMessage(HttpStatusCode.Redirect);
                    redirect.Headers.Location = new Uri("https://evil.example/private"); return redirect;
                }
                return new(HttpStatusCode.OK)
                {
                    Content = new StringContent(scenario == "oversized" ? new string('x', 1024 * 1024 + 1) : json),
                };
            }
            Assert.Equal("graph.facebook.com", request.RequestUri.Host);
            var content = request.RequestUri.AbsolutePath switch
            {
                "/v25.0/333" => "{\"id\":\"333\",\"name\":\"technical_name\",\"status\":\"PUBLISHED\",\"json_version\":\"7.3\",\"validation_errors\":[],\"whatsapp_business_account\":{\"id\":\"222\"},\"health_status\":{\"can_send_message\":\"AVAILABLE\"}}",
                "/v25.0/111" => "{\"id\":\"111\",\"health_status\":{\"can_send_message\":\"AVAILABLE\"}}",
                "/v25.0/333/assets" => "{\"data\":[" + asset + (scenario == "duplicate" ? "," + asset : "") + "]}",
                _ => throw new InvalidOperationException("Unexpected verification request."),
            };
            return new(HttpStatusCode.OK) { Content = new StringContent(content) };
        });
        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://graph.facebook.com/") };
        var settings = Settings(); var provider = new WhatsAppFlowClient(http, Options.Create(settings), new WhatsAppHealth());
        var hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(scenario == "wrong-hash" ? "{}" : json)));
        var result = await provider.VerifyAsync(Account(settings), "333", "technical_name", hash, TestContext.Current.CancellationToken);
        Assert.False(result.AssetAndOwnerMatch); Assert.True(result.Healthy);
        Assert.DoesNotContain(handler.Requests, request => request.RequestUri!.Host == "evil.example");
        if (scenario == "duplicate") Assert.DoesNotContain(handler.Requests, request => request.RequestUri!.Host == "mmg.whatsapp.net");
    }
    // VO1-A (2026-11-06): the official preview runs interactively from the Flow's first screen, with the sample options of its lists:
    // the same data a message that opens the form sends.
    [Fact]
    public async Task Official_preview_runs_interactively_from_the_first_screen_with_the_sample_options()
    {
        const string origin = "https://business.facebook.com/wa/manage/flows/333/preview/?token=private";
        using var handler = PreviewHandler(origin);
        var provider = PreviewProvider(handler);
        var shown = new StructuredFormCatalogOption(Guid.CreateVersion7(), "Alcohol", "Limpieza", Shown: new("ALCOHOL 70%", "Bidón de 5 L"));
        var plain = new StructuredFormCatalogOption(Guid.CreateVersion7(), "Lavandina", null);
        var result = await provider.GetPreviewAsync(Account(Settings()), "333", new("FORM", [Offer("articulo", [shown, plain])]), TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        Assert.StartsWith(origin + "&interactive=true&flow_action=navigate&flow_action_payload=", result.Value.Url, StringComparison.Ordinal);
        var query = HttpUtility.ParseQueryString(new Uri(result.Value.Url).Query);
        Assert.Equal("private", query["token"]);
        Assert.Null(query["debug"]);
        var payload = JsonNode.Parse(query["flow_action_payload"]!)!;
        Assert.Equal("FORM", (string?)payload["screen"]);
        var options = payload["data"]!["articulo_options"]!.AsArray();
        Assert.Equal([shown.Id.ToString("D"), plain.Id.ToString("D")], options.Select(option => (string?)option!["id"]));
        Assert.Equal(["ALCOHOL 70%", "Lavandina"], options.Select(option => (string?)option!["title"]));
        Assert.Equal("Bidón de 5 L", (string?)options[0]!["description"]);
        Assert.Null(options[1]!["description"]);
    }

    // The data travels in the link: each list keeps fewer of its first options when the link would grow too long.
    [Fact]
    public async Task Official_preview_keeps_fewer_options_of_each_list_when_the_link_would_grow_too_long()
    {
        using var handler = PreviewHandler("https://business.facebook.com/wa/manage/flows/333/preview/?token=private");
        var provider = PreviewProvider(handler);
        var catalogs = Enumerable.Range(0, 4).Select(list => Offer("lista_" + list, Enumerable.Range(0, 20).Select(index =>
            new StructuredFormCatalogOption(Guid.CreateVersion7(), "Opción " + index, new string('x', 200))).ToArray())).ToArray();
        var result = await provider.GetPreviewAsync(Account(Settings()), "333", new("FORM", catalogs), TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        var escaped = result.Value.Url[(result.Value.Url.IndexOf("flow_action_payload=", StringComparison.Ordinal) + "flow_action_payload=".Length)..];
        Assert.InRange(escaped.Length, 1, WhatsAppFlowNavigation.PreviewPayloadLimit);
        var data = JsonNode.Parse(HttpUtility.ParseQueryString(new Uri(result.Value.Url).Query)["flow_action_payload"]!)!["data"]!.AsObject();
        Assert.Equal(catalogs.Select(catalog => catalog.Key + "_options"), data.Select(pair => pair.Key));
        foreach (var catalog in catalogs)
        {
            var kept = data[catalog.Key + "_options"]!.AsArray().Select(option => (string?)option!["id"]).ToArray();
            Assert.InRange(kept.Length, 1, 19);
            Assert.Equal(catalog.Options.Take(kept.Length).Select(option => option.Id.ToString("D")), kept);
        }
    }

    // Meta decodes flow_action_payload twice: the browser decodes the query string and Meta decodes it again. A literal % in an
    // option («2 4 D 100%») broke that second decoding: «flow_action_payload debe codificarse en formato de URI». Written as the JSON
    // escape \u0025, the payload reads the same decoded once or twice.
    [Fact]
    public async Task Official_preview_payload_reads_the_same_when_Meta_decodes_it_twice()
    {
        using var handler = PreviewHandler("https://business.facebook.com/wa/manage/flows/333/preview/?token=private");
        var provider = PreviewProvider(handler);
        var option = new StructuredFormCatalogOption(Guid.CreateVersion7(), "Alcohol en gel 70%", "ALCOHOL 96 % (bidón)");
        var result = await provider.GetPreviewAsync(Account(Settings()), "333", new("FORM", [Offer("articulo", [option])]), TestContext.Current.CancellationToken);
        Assert.True(result.IsSuccess);
        var once = HttpUtility.ParseQueryString(result.Value.Url[(result.Value.Url.IndexOf('?', StringComparison.Ordinal) + 1)..])["flow_action_payload"]!;
        Assert.DoesNotContain('%', once);
        var item = JsonNode.Parse(once)!["data"]!["articulo_options"]![0]!;
        Assert.Equal("Alcohol en gel 70%", (string?)item["title"]);
        Assert.Equal("ALCOHOL 96 % (bidón)", (string?)item["description"]);
    }

    private static StubFlowHttpHandler PreviewHandler(string origin) => new(_ => new(HttpStatusCode.OK) { Content = new StringContent(
        "{\"id\":\"333\",\"preview\":{\"preview_url\":\"" + origin + "\",\"expires_at\":\"2026-10-11T13:00:00+0000\"}}") });
    private static WhatsAppFlowClient PreviewProvider(StubFlowHttpHandler handler) =>
        new(new HttpClient(handler, disposeHandler: false) { BaseAddress = new Uri("https://graph.facebook.com/") }, Options.Create(Settings()), new WhatsAppHealth());
    private static StructuredFormCatalogOffer Offer(string key, IReadOnlyList<StructuredFormCatalogOption> options) =>
        new(Guid.CreateVersion7(), key, "Artículo", Guid.CreateVersion7(), 1, "Manual", "Insumos", options);
    private static WhatsAppOptions Settings() => new() { PhoneNumberId = "111", WabaId = "222", AccessToken = "test-token", GraphApiVersion = "v25.0" };
    private static WhatsAppFlowAccountContext Account(WhatsAppOptions settings) => new("222", "111", "v25.0", WhatsAppFlowEnvironment.Fingerprint(settings));
}
