using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// El envío de un formulario por WhatsApp: selección, plantilla, catálogos, idiomas, rechazos y el contrato HTTP. Los Flows y su
/// retiro están en <see cref="WhatsAppFormFlowTests"/> y las respuestas compuestas en <see cref="WhatsAppFormReplyCompositionTests"/>;
/// la ayuda común, en <see cref="WhatsAppFormSendingTestBase"/>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class WhatsAppFormSendingTests(ApiFactory factory) : WhatsAppFormSendingTestBase
{
    private protected override ApiFactory Factory => factory;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Form_send_uses_neutral_selection_and_creates_one_private_durable_outgoing_session(bool useTemplate)
    {
        Assert.SkipUnless(factory.Services.GetService<IStructuredFormPublicationDriver>() is not null,
            "The optional structured form publisher must be installed for this composition test.");
        var clock = new FakeTimeProvider(factory.Clock.GetUtcNow());
        var provider = new CapturingFlowProvider(clock);
        var cloud = new CapturingWhatsAppCloudClient();
        var source = new CapturingStructuredFormSource();
        var templates = new CapturingApprovedFormTemplates();
        await using var host = FormsHost(provider, cloud, source, clock, flowSessionLifetimeHours: 6, templates: templates);
        using var author = await OperatorAsync(host, WhatsAppPermissions.Read, WhatsAppPermissions.Send, "formtemplates.publish");
        using var employee = await OperatorAsync(host, "formrecords.create");
        using var unownedEmployee = await OperatorAsync(host, "formrecords.create");
        var senderId = Guid.Parse(author.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var employeeId = Guid.Parse(employee.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var unownedEmployeeId = Guid.Parse(unownedEmployee.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var definitionId = Guid.NewGuid();
        var versionId = Guid.NewGuid();
        source.Form = new StructuredFormSelectionRow(definitionId, versionId, 1, "FORM",
            new Dictionary<string, string> { ["es"] = "Formulario" }, 1,
            new Dictionary<string, string> { ["es"] = "Completar" });

        var snapshot = Snapshot(catalog: true);
        var question = snapshot.Questions[0];
        var offeredItem = Guid.NewGuid();
        source.Preparation = new([new(question.FieldId, question.Key, "Persona", question.SourceCatalogId!.Value,
            4, "Manual", "Personas", [new(offeredItem, "Texto recibido", "Detalle recibido")])], []);
        var channels = host.Services.GetServices<IStructuredFormChannel>();
        var channel = Assert.Single(channels, item => item.ChannelId == "phone");
        var check = (await channel.CheckAsync(snapshot, Ct)).Value!;
        Assert.Empty(check.Issues);
        var operationId = Guid.NewGuid();
        var publication = new StructuredFormPublicationRequest(operationId, definitionId, versionId, senderId,
            ["formtemplates.publish"], "test-publication-fingerprint", check.ProfileRevision,
            check.Cultures.Select(item => new StructuredFormPublicationCulture(item.Culture, item.CompilationFingerprint)).ToArray(), snapshot);
        Assert.True((await channel.AcceptAsync(publication, Ct)).IsSuccess);

        var worker = host.Services.GetRequiredService<WhatsAppFlowProcessor>();
        for (var step = 0; step < 12; step++)
        {
            await worker.ProcessNextAsync(operationId, Ct);
            clock.Advance(TimeSpan.FromSeconds(16));
        }
        var binding = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppFlowBinding>()
            .Where(value => value.VersionId == versionId && value.Culture == "es").SingleAsync(Ct));
        Assert.Equal(WhatsAppFlowPublicationState.Published, binding.State);

        var contactId = await factory.InTransactionAsync(services =>
        {
            var contact = WhatsAppContact.Create(TestPhones.Unique().Value.TrimStart('+'), null,
                "Form employee", clock.GetUtcNow().UtcDateTime.AddHours(useTemplate ? -25 : 0));
            contact.LinkUser(employeeId);
            services.GetRequiredService<IWhatsAppContactRepository>().Add(contact);
            return Task.FromResult(contact.Id);
        });
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, author.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader));
        using var choices = await client.GetAsync($"/api/whatsapp/chats/{contactId}/forms", Ct);
        Assert.Equal(HttpStatusCode.OK, choices.StatusCode);
        var context = (await choices.ReadJsonAsync()).GetProperty("recipientContextRevision").GetString();
        Assert.NotNull(context);
        using var prepared = await client.GetAsync($"/api/whatsapp/chats/{contactId}/forms/{definitionId}/versions/{versionId}/preparation", Ct);
        Assert.Equal(HttpStatusCode.OK, prepared.StatusCode);
        var preparedJson = await prepared.ReadJsonAsync();
        Assert.Equal(context, preparedJson.GetProperty("recipientContextRevision").GetString());
        using var missingTemplateVersion = await client.GetAsync(
            $"/api/whatsapp/chats/{contactId}/forms/{definitionId}/versions/{Guid.NewGuid()}/template", Ct);
        Assert.Equal(HttpStatusCode.Conflict, missingTemplateVersion.StatusCode);
        var preparedCatalog = preparedJson.GetProperty("preparation").GetProperty("catalogs")[0];
        Assert.Equal(1, preparedCatalog.GetProperty("count").GetInt32());
        Assert.Equal(3, preparedCatalog.EnumerateObject().Count());
        Assert.False(preparedCatalog.TryGetProperty("options", out _));
        using var denied = await OperatorAsync(host, WhatsAppPermissions.Read);
        using var deniedPreparation = await denied.GetAsync($"/api/whatsapp/chats/{contactId}/forms/{definitionId}/versions/{versionId}/preparation", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedPreparation.StatusCode);
        using var missingVersion = await client.GetAsync($"/api/whatsapp/chats/{contactId}/forms/{definitionId}/versions/{Guid.NewGuid()}/preparation", Ct);
        Assert.Equal(HttpStatusCode.Conflict, missingVersion.StatusCode);
        var templateUrl = $"/api/whatsapp/chats/{contactId}/forms/{definitionId}/versions/{versionId}/template";
        using var forbiddenTemplate = await denied.GetAsync(templateUrl, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenTemplate.StatusCode);
        using var noTemplate = await client.GetAsync(templateUrl, Ct);
        Assert.Equal(HttpStatusCode.Conflict, noTemplate.StatusCode);
        Assert.Equal(WhatsAppTemplateErrors.Unavailable.Code, (await noTemplate.ReadJsonAsync()).GetProperty("code").GetString());
        var messageUrl = $"/api/whatsapp/chats/{contactId}/form-messages";
        var outgoingWorker = new WhatsAppOutgoingDriver(host.Services);
        if (useTemplate)
        {
            using var outsideWindow = await client.PostAsJsonAsync(messageUrl,
                new { requestId = Guid.NewGuid(), definitionId, versionId, expectedModeRevision = 0, expectedRecipientContextRevision = context }, Ct);
            Assert.Equal(HttpStatusCode.Conflict, outsideWindow.StatusCode);
            Assert.Equal(WhatsAppChatErrors.WindowClosedCode, (await outsideWindow.ReadJsonAsync()).GetProperty("code").GetString());
            var approved = new WhatsAppApprovedChatTemplate("form_" + binding.MetaFlowId, "es",
                "Tenemos un formulario para que completes.", "Abrir");
            templates.Template = approved;
            using var available = await client.GetAsync(templateUrl, Ct);
            Assert.Equal(HttpStatusCode.OK, available.StatusCode);
            var preview = await available.ReadJsonAsync();
            Assert.Equal(approved.Body, preview.GetProperty("body").GetString());
            Assert.Equal(approved.ButtonText, preview.GetProperty("buttonText").GetString());
            Assert.Equal(approved.Revision, preview.GetProperty("revision").GetString());
            Assert.Equal(binding.MetaFlowId, templates.FlowId);
            using var customBody = await client.PostAsJsonAsync(messageUrl,
                new { requestId = Guid.NewGuid(), definitionId, versionId, expectedModeRevision = 0,
                    expectedRecipientContextRevision = context, templateConsent = true,
                    expectedTemplateRevision = approved.Revision, message = "Texto que no pasó por Meta" }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, customBody.StatusCode);
            using var changed = await client.PostAsJsonAsync(messageUrl,
                new { requestId = Guid.NewGuid(), definitionId, versionId, expectedModeRevision = 0,
                    expectedRecipientContextRevision = context, templateConsent = true, expectedTemplateRevision = new string('0', 64) }, Ct);
            Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
            Assert.Equal(WhatsAppTemplateErrors.Changed.Code, (await changed.ReadJsonAsync()).GetProperty("code").GetString());

            // A refusal before contacting Meta leaves this recipient's next turn free.
            using var pending = await client.PostAsJsonAsync(messageUrl,
                new { requestId = Guid.NewGuid(), definitionId, versionId, expectedModeRevision = 0,
                    expectedRecipientContextRevision = context, templateConsent = true, expectedTemplateRevision = approved.Revision }, Ct);
            Assert.Equal(HttpStatusCode.Accepted, pending.StatusCode);
            var pendingPath = (await pending.ReadJsonAsync()).GetProperty("recoveryPath").GetString();
            templates.Template = approved with { Body = "El cuerpo aprobado cambió." };
            await outgoingWorker.ProcessContactAsync(contactId, Ct);
            using var failed = await client.GetAsync(pendingPath, Ct);
            var failedJson = await failed.ReadJsonAsync();
            Assert.Equal("Failed", failedJson.GetProperty("state").GetString());
            Assert.Equal(WhatsAppTemplateErrors.Changed.Code, failedJson.GetProperty("failureCode").GetString());
            Assert.Empty(cloud.Messages);
            templates.Template = approved;
        }
        var sendStartedAtUtc = clock.GetUtcNow().UtcDateTime;
        var request = new { requestId = Guid.NewGuid(), definitionId, versionId, expectedModeRevision = 0,
            expectedRecipientContextRevision = context, message = useTemplate ? null : "Completá este formulario",
            templateConsent = useTemplate, expectedTemplateRevision = templates.Template?.Revision };
        using var accepted = await client.PostAsJsonAsync($"/api/whatsapp/chats/{contactId}/form-messages", request, Ct);
        Assert.True(accepted.StatusCode == HttpStatusCode.Accepted, await accepted.Content.ReadAsStringAsync(Ct));
        var queued = await accepted.ReadJsonAsync();
        var outgoingId = queued.GetProperty("id").GetGuid();
        var sessionExpiry = await factory.ExecuteDbContextAsync(db => db.Set<WhatsAppOutgoingMessage>()
            .Where(outgoing => outgoing.Id == outgoingId).Select(outgoing => outgoing.FlowSession!.ExpiresAtUtc).SingleAsync(Ct));
        Assert.Equal(sendStartedAtUtc.AddHours(6), sessionExpiry);
        Assert.Equal("Flow", queued.GetProperty("kind").GetString());
        using var replay = await client.PostAsJsonAsync($"/api/whatsapp/chats/{contactId}/form-messages", request, Ct);
        Assert.Equal(HttpStatusCode.Accepted, replay.StatusCode);
        Assert.Equal(queued.GetProperty("id").GetGuid(), (await replay.ReadJsonAsync()).GetProperty("id").GetGuid());
        source.Preparation = new([], []);
        await outgoingWorker.ProcessContactAsync(contactId, Ct);
        var sentFlow = Assert.IsType<WhatsAppFlowMessageResponse>(Assert.Single(cloud.Messages));
        Assert.Equal(templates.Template, sentFlow.Template);
        if (templates.Template is { } template)
            Assert.Equal(template.Body, sentFlow.Body);
        Assert.Equal("Abrir formulario", sentFlow.ButtonText);
        Assert.Equal(offeredItem, Assert.Single(Assert.Single(sentFlow.Catalogs).Options).Id);
        Assert.Equal("Texto recibido", sentFlow.Catalogs[0].Options[0].Text);
        var payload = WhatsAppMessagePayload.Build(sentFlow, new WhatsAppOptions { WabaId = sentFlow.Account.WabaId,
            PhoneNumberId = sentFlow.Account.PhoneNumberId, GraphApiVersion = sentFlow.Account.GraphApiVersion });
        var action = useTemplate
            ? payload["template"]!["components"]![0]!["parameters"]![0]!["action"]
            : payload["interactive"]!["action"]!["parameters"];
        Assert.NotNull(action);
        Assert.Equal(sentFlow.FlowToken, action["flow_token"]!.GetValue<string>());
        var initialData = useTemplate ? action["flow_action_data"] : action["flow_action_payload"]!["data"];
        var initial = initialData![question.Key + "_options"]![0]!;
        Assert.Equal(offeredItem.ToString("D"), initial["id"]!.GetValue<string>());
        Assert.Equal("Texto recibido", initial["title"]!.GetValue<string>());
        Assert.Equal("Detalle recibido", initial["description"]!.GetValue<string>());
        Assert.Null(initial["code"]);
        var unownedContactId = await CreateLinkedContactAsync(unownedEmployeeId, clock);
        using var unownedChoices = await client.GetAsync($"/api/whatsapp/chats/{unownedContactId}/forms", Ct);
        var unownedContext = (await unownedChoices.ReadJsonAsync()).GetProperty("recipientContextRevision").GetString();
        var unownedRequest = new { requestId = Guid.NewGuid(), definitionId, versionId, expectedModeRevision = 0,
            expectedRecipientContextRevision = unownedContext, message = "Completá este formulario" };
        using var unownedAccepted = await client.PostAsJsonAsync($"/api/whatsapp/chats/{unownedContactId}/form-messages", unownedRequest, Ct);
        Assert.True(unownedAccepted.StatusCode == HttpStatusCode.Accepted, await unownedAccepted.Content.ReadAsStringAsync(Ct));
        provider.OwnsPhone = false;
        await outgoingWorker.ProcessContactAsync(unownedContactId, Ct);
        Assert.Single(cloud.Messages);
        var path = (await unownedAccepted.ReadJsonAsync()).GetProperty("recoveryPath").GetString();
        using var outcome = await client.GetAsync(path, Ct);
        Assert.Equal("Failed", (await outcome.ReadJsonAsync()).GetProperty("state").GetString());
    }
}

/// <summary>
/// Ayuda común de las pruebas de formularios por WhatsApp, partidas en tres clases por tema (envío, Flows y respuestas) para que
/// cada una vaya a su colección de <see cref="ApiTestCollectionFactory"/> y corran a la vez. Cada clase da la
/// <see cref="ApiFactory"/> de su colección. Queda en este archivo porque los exportadores de ejemplos HTTP fijan su procedencia.
/// </summary>
public abstract class WhatsAppFormSendingTestBase
{
    private protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>La de la colección de cada clase: con ella arman hosts, actores y contactos las ayudas de acá.</summary>
    private protected abstract ApiFactory Factory { get; }

    private protected static StructuredFormCheckRequest Snapshot(bool catalog = false)
    {
        var fieldId = Guid.NewGuid();
        return new StructuredFormCheckRequest(1, "es",
            new Dictionary<string, string> { ["es"] = "Formulario", ["en"] = "Form" },
            new Dictionary<string, string> { ["es"] = "Completar", ["en"] = "Submit" },
            [new StructuredFormQuestion(fieldId, "field_" + fieldId.ToString("N"), catalog ? "choice" : "shortText",
                new Dictionary<string, string> { ["es"] = "Nombre", ["en"] = "Name" }, null, false, catalog ? null : 100, null, catalog ? Guid.NewGuid() : null)],
            ["es", "en"]);
    }

    private protected Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> FormsHost(CapturingFlowProvider provider,
        CapturingWhatsAppCloudClient cloud, CapturingStructuredFormSource? source, FakeTimeProvider clock,
        int flowSessionLifetimeHours = 24, IWhatsAppChatTemplates? templates = null) =>
        Factory.WithWebHostBuilder(builder => builder.UseSetting("WhatsApp:WabaId", "222")
            .ConfigureTestServices(services =>
        {
            // RC3-A: the time to answer a form is Configuración › WhatsApp, read on each send.
            services.RemoveAll<IWhatsAppSettingsReader>();
            services.AddScoped<IWhatsAppSettingsReader>(_ => new FixedWhatsAppSettingsReader(flowSessionLifetimeHours: flowSessionLifetimeHours));
            services.RemoveAll<IWhatsAppFlowProvider>(); services.AddSingleton<IWhatsAppFlowProvider>(provider);
            services.RemoveAll<IWhatsAppCloudClient>(); services.AddSingleton<IWhatsAppCloudClient>(cloud);
            if (templates is not null)
            {
                services.RemoveAll<IWhatsAppChatTemplates>();
                services.AddSingleton(templates);
            }
            if (source is not null)
            {
                services.RemoveAll<IStructuredFormSource>(); services.AddSingleton<IStructuredFormSource>(source);
            }
            services.RemoveAll<TimeProvider>(); services.AddSingleton<TimeProvider>(clock);
            services.AddFakeLogging();
        }));

    private protected Task<Guid> CreateLinkedContactAsync(Guid userId, TimeProvider clock) => Factory.InTransactionAsync(services =>
    {
        var contact = WhatsAppContact.Create(TestPhones.Unique().Value.TrimStart('+'), null,
            "Form recipient", clock.GetUtcNow().UtcDateTime);
        contact.LinkUser(userId);
        services.GetRequiredService<IWhatsAppContactRepository>().Add(contact);
        return Task.FromResult(contact.Id);
    });

    private protected async Task<HttpClient> OperatorAsync(Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactory<Program> host,
        params string[] permissions)
    {
        var userId = await Factory.InTransactionAsync(async services =>
        {
            var roleName = "form-send-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(roleName, null, permissions, Ct);
            var user = await services.GetRequiredService<IUserRepository>().CreateAsync(
                Email.Create(roleName + "@example.com").Value, null, false, "Operador", "es", Ct);
            await services.GetRequiredService<IUserRepository>().SetRolesAsync(user.Id, [roleName], Ct);
            return user.Id;
        });
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, userId.ToString());
        return client;
    }

    private protected Task<Guid> FixtureEmployeeAsync(string culture) => Factory.InTransactionAsync(async services =>
    {
        var roleName = "http-form-employee-" + Guid.NewGuid().ToString("N");
        await services.GetRequiredService<IRoleRepository>().CreateAsync(roleName, null, ["formrecords.create"], Ct);
        var users = services.GetRequiredService<IUserRepository>();
        var user = await users.CreateAsync(Email.Create(roleName + "@example.com").Value, null, false, "Empleado de prueba", culture, Ct);
        await users.SetRolesAsync(user.Id, [roleName], Ct); return user.Id;
    });

    private protected static JsonObject LanguageDraftAttempt(JsonElement saved)
    {
        var definition = saved.GetProperty("definition");
        var attempt = JsonNode.Parse(definition.GetRawText())!.AsObject();
        foreach (var key in new[] { "id", "prefixLocked", "revision", "offerWhen", "conversationProblems" }) attempt.Remove(key);
        attempt["expectedRevision"] = definition.GetProperty("revision").GetInt64();
        attempt["requestId"] = Guid.NewGuid().ToString();
        var fields = attempt["draft"]!["fields"]!.AsArray();
        for (var index = 0; index < fields.Count; index++)
        {
            fields[index]!["localId"] = "field-" + index;
            fields[index]!.AsObject().Remove("key");
        }
        return attempt;
    }
}
