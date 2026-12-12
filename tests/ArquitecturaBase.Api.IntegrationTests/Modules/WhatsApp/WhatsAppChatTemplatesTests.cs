using System.Net;
using System.Text;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

public sealed class WhatsAppChatTemplatesTests
{
    private const string ResumeBody = "Hola. ¿Seguimos con tu consulta?";
    private const string FlowBody = "Completá el formulario pendiente.";
    private const string FlowButton = """{"type":"FLOW","text":"Abrir formulario","flow_id":789,"flow_action":"NAVIGATE","navigate_screen":"START"}""";
    private const string QuickReplyButton = """{"type":"QUICK_REPLY","text":"Continuar"}""";

    [Fact]
    public async Task Resume_requires_the_configured_account_name_and_language_and_an_approved_quick_reply()
    {
        using var scenario = new Scenario(Template("resume_es", "es_AR", "APPROVED", ResumeBody, QuickReplyButton),
            resumeName: "resume_es", resumeLanguage: "es_AR");
        var result = await scenario.Client.FindResumeAsync(TestContext.Current.CancellationToken);

        var template = Assert.IsType<WhatsAppApprovedChatTemplate>(result.Value);
        Assert.Equal(new("resume_es", "es_AR", ResumeBody, "Continuar"), template);
        Assert.NotEqual(template.Revision, (template with { ButtonText = "Seguir" }).Revision);
        Assert.NotEqual(template.Revision, (template with { Name = "another_template" }).Revision);
        Assert.Equal(64, template.Revision.Length);
        Assert.StartsWith("/v25.0/123/phone_numbers?", scenario.Handler.Paths[0], StringComparison.Ordinal);
        Assert.StartsWith("/v25.0/123/message_templates?name=resume_es&", scenario.Handler.Paths[1], StringComparison.Ordinal);
        Assert.All(scenario.Handler.Authorization, value => Assert.Equal("Bearer test-token", value));
    }

    [Theory]
    [InlineData("APPROVED", "es", ResumeBody, QuickReplyButton)]
    [InlineData("PENDING", "es_AR", ResumeBody, QuickReplyButton)]
    [InlineData("PAUSED", "es_AR", ResumeBody, QuickReplyButton)]
    [InlineData("APPROVED", "es_AR", "Hola {{1}}", QuickReplyButton)]
    [InlineData("APPROVED", "es_AR", ResumeBody, FlowButton)]
    public async Task Resume_does_not_return_an_incompatible_template(string status, string language, string body, string button)
    {
        using var scenario = new Scenario(Template("resume_es", language, status, body, button),
            resumeName: "resume_es", resumeLanguage: "es_AR");
        var result = await scenario.Client.FindResumeAsync(TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppTemplateErrors.Unavailable, result.Error);
    }

    [Fact]
    public async Task Flow_requires_approved_template_for_the_exact_flow_version_language_and_first_screen()
    {
        using var scenario = new Scenario(Template("form_789", "es", "APPROVED", FlowBody, FlowButton));

        var result = await scenario.Client.FindFlowAsync("789", "es", "START", TestContext.Current.CancellationToken);
        Assert.Equal(new("form_789", "es", FlowBody, "Abrir formulario"), result.Value);

        result = await scenario.Client.FindFlowAsync("789", "es", "DIFFERENT", TestContext.Current.CancellationToken);
        Assert.Equal(WhatsAppTemplateErrors.Unavailable, result.Error);

        result = await scenario.Client.FindFlowAsync("789", "en", "START", TestContext.Current.CancellationToken);
        Assert.Equal(WhatsAppTemplateErrors.Unavailable, result.Error);

        result = await scenario.Client.FindFlowAsync("990", "es", "START", TestContext.Current.CancellationToken);
        Assert.Equal(WhatsAppTemplateErrors.Unavailable, result.Error);
    }

    [Fact]
    public async Task Account_mismatch_prevents_catalog_lookup_and_a_provider_outage_is_distinct_from_missing_approval()
    {
        var body = Template("retomar_conversacion", "es", "APPROVED", ResumeBody, QuickReplyButton);
        using var mismatch = new Scenario(body, belongs: false);
        var result = await mismatch.Client.FindResumeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(WhatsAppTemplateErrors.Unavailable, result.Error);
        Assert.Single(mismatch.Handler.Paths);

        using var unavailable = new Scenario(body, status: HttpStatusCode.ServiceUnavailable);
        result = await unavailable.Client.FindResumeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(WhatsAppTemplateErrors.LookupUnavailable, result.Error);
    }

    [Fact]
    public async Task Templates_need_the_webhook_to_receive_the_contact_reply()
    {
        var body = Template("retomar_conversacion", "es", "APPROVED", ResumeBody, QuickReplyButton);
        using var scenario = new Scenario(body, webhook: false);

        var result = await scenario.Client.FindResumeAsync(TestContext.Current.CancellationToken);
        Assert.Equal(WhatsAppTemplateErrors.Unavailable, result.Error);
        result = await scenario.Client.FindFlowAsync("789", "es", "START", TestContext.Current.CancellationToken);
        Assert.Equal(WhatsAppTemplateErrors.Unavailable, result.Error);
        Assert.Empty(scenario.Handler.Paths);
    }

    [Theory]
    [InlineData("""{"type":"FLOW","text":"Abrir formulario","flow_id":900,"flow_action":"NAVIGATE","navigate_screen":"START"}""")]
    [InlineData("""{"type":"FLOW","text":"Abrir formulario","flow_id":789,"flow_action":"DATA_EXCHANGE","navigate_screen":"START"}""")]
    [InlineData("""{"type":"FLOW","text":"Abrir formulario","flow_action":"NAVIGATE","navigate_screen":"START"}""")]
    public async Task A_matching_template_name_is_not_proof_of_the_flow_button_binding(string button)
    {
        using var scenario = new Scenario(Template("form_789", "es", "APPROVED", FlowBody, button));

        var result = await scenario.Client.FindFlowAsync("789", "es", "START", TestContext.Current.CancellationToken);

        Assert.Equal(WhatsAppTemplateErrors.Unavailable, result.Error);
    }

    [Fact]
    public void Resume_uses_the_approved_template_and_sends_the_reply_payload_without_free_text()
    {
        var template = new WhatsAppApprovedChatTemplate("resume_es", "es_AR", ResumeBody, "Continuar");
        var message = new WhatsAppResumeTemplateMessage(PhoneNumber.Create("+12025550123").Value, template, "RESUME:test");

        var payload = WhatsAppMessagePayload.Build(message, new WhatsAppOptions());

        Assert.Equal("template", payload["type"]!.GetValue<string>());
        Assert.Equal("resume_es", payload["template"]!["name"]!.GetValue<string>());
        Assert.Equal("es_AR", payload["template"]!["language"]!["code"]!.GetValue<string>());
        var component = Assert.Single(payload["template"]!["components"]!.AsArray());
        Assert.Equal("quick_reply", component!["sub_type"]!.GetValue<string>());
        Assert.Equal("0", component["index"]!.GetValue<string>());
        var parameter = Assert.Single(component["parameters"]!.AsArray());
        Assert.Equal("RESUME:test", parameter!["payload"]!.GetValue<string>());
        Assert.Null(payload["text"]);
        Assert.DoesNotContain(ResumeBody, payload.ToJsonString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Flow_template_keeps_the_sealed_token_and_initial_screen_data_without_the_interactive_envelope()
    {
        var account = new WhatsAppFlowAccountContext("123", "456", "v25.0", "fixture");
        var message = new WhatsAppFlowMessageResponse(PhoneNumber.Create("+12025550123").Value,
            FlowBody, "Abrir formulario", "789", "sealed-token", "START", account)
        {
            Template = new("form_789", "es", FlowBody, "Abrir formulario"),
            Texts = new Dictionary<string, string> { ["notice"] = "Información del formulario" },
            Flags = new Dictionary<string, bool> { ["show_notice"] = true },
        };

        var payload = WhatsAppMessagePayload.Build(message, new WhatsAppOptions { WabaId = "123", PhoneNumberId = "456" });

        Assert.Equal("template", payload["type"]!.GetValue<string>());
        Assert.Null(payload["interactive"]);
        Assert.Equal("form_789", payload["template"]!["name"]!.GetValue<string>());
        var component = Assert.Single(payload["template"]!["components"]!.AsArray());
        Assert.Equal("flow", component!["sub_type"]!.GetValue<string>());
        var parameter = Assert.Single(component["parameters"]!.AsArray());
        Assert.Equal("action", parameter!["type"]!.GetValue<string>());
        var action = parameter["action"]!;
        Assert.Equal("sealed-token", action["flow_token"]!.GetValue<string>());
        Assert.Equal("Información del formulario", action["flow_action_data"]!["notice"]!.GetValue<string>());
        Assert.True(action["flow_action_data"]!["show_notice"]!.GetValue<bool>());
        Assert.Null(action["flow_action_data"]!["screen"]);
    }

    private static string Template(string name, string language, string status, string body, string button) =>
        $$"""
        {"data":[{"name":"{{name}}","language":"{{language}}","status":"{{status}}","category":"UTILITY",
        "components":[{"type":"BODY","text":"{{body}}"},{"type":"BUTTONS","buttons":[{{button}}]}]}]}
        """;

    private sealed class Scenario : IDisposable
    {
        private readonly HttpClient http;

        public Scenario(string response, bool belongs = true, HttpStatusCode status = HttpStatusCode.OK,
            string resumeName = "retomar_conversacion", string resumeLanguage = "es", bool webhook = true)
        {
            Handler = new(response, belongs, status);
            http = new(Handler) { BaseAddress = WhatsAppCloudClient.GraphApiAddress };
            var options = Options.Create(new WhatsAppOptions
            {
                WabaId = "123",
                PhoneNumberId = "456",
                AccessToken = "test-token",
                AppSecret = webhook ? "test-app-secret" : null,
                VerifyToken = webhook ? "test-verify-token" : null,
                Templates = new() { Resume = resumeName, ResumeLanguage = resumeLanguage },
            });
            Client = new(http, options, new WhatsAppFlowClient(http, options, new WhatsAppHealth()));
        }

        public GraphHandler Handler { get; }
        public WhatsAppChatTemplatesClient Client { get; }

        public void Dispose() => http.Dispose();
    }

    private sealed class GraphHandler(string response, bool belongs, HttpStatusCode status) : HttpMessageHandler
    {
        public List<string> Paths { get; } = [];
        public List<string> Authorization { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            Assert.Equal(WhatsAppCloudClient.GraphApiAddress.Host, request.RequestUri!.Host);
            Paths.Add(request.RequestUri.PathAndQuery);
            Authorization.Add(request.Headers.Authorization!.ToString());
            var isMembership = request.RequestUri.AbsolutePath.EndsWith("/phone_numbers", StringComparison.Ordinal);
            var json = isMembership ? belongs ? """{"data":[{"id":"456"}]}""" : """{"data":[{"id":"987"}]}""" : response;
            return Task.FromResult(new HttpResponseMessage(isMembership ? HttpStatusCode.OK : status)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            });
        }
    }
}
