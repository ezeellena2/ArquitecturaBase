using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Wolverine;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// ADR 0039 (MW4, H8): el retiro de Flows corre por avisos de Wolverine al cambiar el formulario (baja, reemplazo o borrado), al cerrarse la
/// última sesión abierta por respuesta del destinatario y también cuando una sesión abierta vence por reloj (<c>ExpiresAtUtc</c>) sin que
/// nadie la conteste ni vuelva a escribir en la base.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppFlowDeprecationsPendingTests(ApiFactory factory)
{
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Deactivating_a_published_form_without_open_sessions_deprecates_its_flow_via_wolverine()
    {
        Assert.SkipUnless(factory.Services.GetService<IStructuredFormPublicationDriver>() is not null,
            "The optional structured form publisher must be installed for this composition test.");

        var clock = new FakeTimeProvider(TimeProvider.System.GetUtcNow());
        var provider = new CapturingFlowProvider(clock);
        await using var api = await CreateApiAsync(provider, clock, fastScheduledPolling: false);
        var (authorId, _) = await SeedActorsAsync(api.Services);
        using var author = api.CreateAuthenticatedClient(authorId);

        var (definitionId, versionId, _) = await PublishFormAsync(author);

        using var deactivated = await author.PostAsJsonAsync(
            $"/api/forms/definitions/{definitionId}/deactivation",
            new { expectedRevision = 1 },
            Ct);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        await WaitForDeprecatedAsync(api.Services, versionId);
        Assert.Equal(1, provider.Deprecation.Posts);
    }

    [Fact]
    public async Task Open_session_schedules_deprecation_for_its_expiry_and_answering_it_deprecates_immediately()
    {
        Assert.SkipUnless(factory.Services.GetService<IStructuredFormPublicationDriver>() is not null,
            "The optional structured form publisher must be installed for this composition test.");

        var now = TimeProvider.System.GetUtcNow();
        var clock = new FakeTimeProvider(new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero));
        var provider = new CapturingFlowProvider(clock);
        var cloud = new CapturingFormSendCloud();
        await using var api = await CreateApiAsync(provider, clock, fastScheduledPolling: false, cloud: cloud);
        var (authorId, employeeId) = await SeedActorsAsync(api.Services);
        var (contactId, waId) = await SeedLinkedContactAsync(api.Services, employeeId, clock.GetUtcNow().UtcDateTime);
        using var author = api.CreateAuthenticatedClient(authorId);

        var (definitionId, versionId, questionKey) = await PublishFormAsync(author);
        var (session, flowToken) = await SendFormSessionAsync(api.Services, author, contactId, definitionId, versionId, cloud);

        using var deactivated = await author.PostAsJsonAsync(
            $"/api/forms/definitions/{definitionId}/deactivation",
            new { expectedRevision = 1 },
            Ct);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        var scheduledAt = await WaitForScheduledDeprecationAsync(api.Services);
        var expectedDelay = new DateTimeOffset(session.ExpiresAtUtc, TimeSpan.Zero) - clock.GetUtcNow();
        var actualDelay = scheduledAt - TimeProvider.System.GetUtcNow();
        Assert.True(Math.Abs((actualDelay - expectedDelay).TotalSeconds) < 10);
        Assert.Equal(0, provider.Deprecation.Posts);

        await PostSignedFlowReplyAsync(api, waId, flowToken, questionKey, clock.GetUtcNow().UtcDateTime);

        await WaitForDeprecatedAsync(api.Services, versionId);
        Assert.Equal(1, provider.Deprecation.Posts);
    }

    [Fact]
    public async Task Unanswered_open_session_that_expires_by_clock_without_database_writes_triggers_scheduled_deprecation()
    {
        Assert.SkipUnless(factory.Services.GetService<IStructuredFormPublicationDriver>() is not null,
            "The optional structured form publisher must be installed for this composition test.");

        // Real system clock so Wolverine's scheduled durability polling releases the envelope as soon as ExpiresAtUtc passes.
        var provider = new CapturingFlowProvider(TimeProvider.System);
        var cloud = new CapturingFormSendCloud();
        await using var api = await CreateApiAsync(provider, TimeProvider.System, fastScheduledPolling: true, cloud: cloud);
        var (authorId, employeeId) = await SeedActorsAsync(api.Services);
        var (contactId, _) = await SeedLinkedContactAsync(api.Services, employeeId, TimeProvider.System.GetUtcNow().UtcDateTime);
        using var author = api.CreateAuthenticatedClient(authorId);

        var (definitionId, versionId, _) = await PublishFormAsync(author);
        var (session, _) = await SendFormSessionAsync(api.Services, author, contactId, definitionId, versionId, cloud);

        // Shorten the open session's remaining lifetime to 1.5 s before deactivating; after deactivation, nobody writes to the database.
        var shortExpiryUtc = TimeProvider.System.GetUtcNow().UtcDateTime.AddMilliseconds(1500);
        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlInterpolatedAsync(
                $"""UPDATE "WhatsAppFlowSessions" SET "ExpiresAtUtc" = {shortExpiryUtc} WHERE "Id" = {session.Id}""",
                Ct);
        }

        using var deactivated = await author.PostAsJsonAsync(
            $"/api/forms/definitions/{definitionId}/deactivation",
            new { expectedRevision = 1 },
            Ct);
        Assert.Equal(HttpStatusCode.OK, deactivated.StatusCode);

        // Immediately after deactivation the session is still open, so Meta has not been called yet.
        Assert.Equal(0, provider.Deprecation.Posts);

        // Without any answer or write, once shortExpiryUtc passes, Wolverine fires the scheduled deprecation notice and retires the Flow.
        await WaitForDeprecatedAsync(api.Services, versionId);
        Assert.Equal(1, provider.Deprecation.Posts);
    }

    private async Task<IsolatedApi> CreateApiAsync(
        CapturingFlowProvider provider,
        TimeProvider clock,
        bool fastScheduledPolling,
        CapturingFormSendCloud? cloud = null)
    {
        var connection = factory.NewDatabaseConnectionString("wa_flow_deprec");
        var keyPrefix = "test:flow_deprec:" + Guid.NewGuid().ToString("N");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var publicationDriver = factory.Services.GetRequiredService<IStructuredFormPublicationDriver>();
        var api = factory.WithWebHostBuilder(builder =>
        {
            publicationDriver.EnableBackgroundPublication(builder);
            builder
                .UseSetting("ConnectionStrings:appdb", connection)
                .UseSetting("Caching:KeyPrefix", keyPrefix)
                .UseSetting("WhatsApp:WabaId", "222")
                .UseSetting("WhatsApp:ProcessFlowsInBackground", "true")
                .UseSetting("WhatsApp:ProcessOutgoingInBackground", cloud is not null ? "true" : "false")
                .ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppFlowProvider>(provider));
                services.Replace(ServiceDescriptor.Singleton<TimeProvider>(clock));
                services.Replace(ServiceDescriptor.Singleton<IWhatsAppFlowProcessor>(sp =>
                    new ClockAdvancingFlowProcessor(sp.GetRequiredService<WhatsAppFlowProcessor>(), clock)));
                if (cloud is not null)
                {
                    services.Replace(ServiceDescriptor.Singleton<IWhatsAppCloudClient>(cloud));
                    services.Replace(ServiceDescriptor.Singleton<IWhatsAppDispatchCoordinator>(sp =>
                        new WhatsAppDispatchCoordinator(sp.GetRequiredService<RedisCache>(), clock)));
                }

                if (fastScheduledPolling)
                {
                    services.ConfigureWolverine(options =>
                    {
                        options.Durability.ScheduledJobFirstExecution = TimeSpan.FromMilliseconds(100);
                        options.Durability.ScheduledJobPollingTime = TimeSpan.FromMilliseconds(200);
                    });
                }
            });
        });
        await api.Services.SeedDatabaseAsync(Ct);
        return new IsolatedApi(api, connection);
    }

    private static async Task<(Guid AuthorId, Guid EmployeeId)> SeedActorsAsync(IServiceProvider root)
    {
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;
        Guid authorId = Guid.Empty;
        Guid employeeId = Guid.Empty;
        await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            var authorRole = "deprec-author-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(
                authorRole,
                null,
                ["whatsapp.read", "whatsapp.send", "formtemplates.read", "formtemplates.manage", "formtemplates.publish", "formrecords.read"],
                ct);
            var employeeRole = "deprec-emp-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(
                employeeRole,
                null,
                ["formrecords.create"],
                ct);
            var users = services.GetRequiredService<IUserRepository>();
            var author = await users.CreateAsync(Email.Create(authorRole + "@example.test").Value, null, false, "Autor", "es", ct);
            await users.SetRolesAsync(author.Id, [authorRole], ct);
            authorId = author.Id;

            var phone = PhoneNumber.Create("+549115500" + Random.Shared.Next(1000, 9999)).Value;
            var employee = await users.CreateAsync(Email.Create(employeeRole + "@example.test").Value, phone, true, "Destinatario", "es", ct);
            await users.SetRolesAsync(employee.Id, [employeeRole], ct);
            employeeId = employee.Id;
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);
        return (authorId, employeeId);
    }

    private static async Task<(Guid ContactId, string WaId)> SeedLinkedContactAsync(IServiceProvider root, Guid employeeId, DateTime nowUtc)
    {
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;
        Guid contactId = Guid.Empty;
        string waId = "";
        await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var user = await db.Users.SingleAsync(u => u.Id == employeeId, ct);
            waId = user.PhoneNumber!.TrimStart('+');
            var contact = WhatsAppContact.Create(waId, null, "Destinatario", nowUtc);
            contact.LinkUser(employeeId);
            db.Set<WhatsAppContact>().Add(contact);
            contactId = contact.Id;
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);
        return (contactId, waId);
    }

    private static async Task<(Guid DefinitionId, Guid VersionId, string QuestionKey)> PublishFormAsync(HttpClient author)
    {
        var payload = new JsonObject
        {
            ["requestId"] = Guid.NewGuid().ToString(),
            ["name"] = new JsonObject { ["es"] = "Formulario con retiro" },
            ["prefix"] = "R" + Guid.NewGuid().ToString("N")[..8],
            ["draft"] = new JsonObject
            {
                ["format"] = 1,
                ["culture"] = "es",
                ["submitLabel"] = new JsonObject { ["es"] = "Enviar" },
                ["fields"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["localId"] = "first",
                        ["type"] = "shortText",
                        ["label"] = new JsonObject { ["es"] = "Nota" },
                        ["required"] = true,
                        ["maxLength"] = 120,
                    },
                },
            },
        };

        using var created = await author.PostAsJsonAsync("/api/forms/definitions", payload, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saved = await created.ReadJsonAsync();
        var definition = saved.GetProperty("definition");
        var definitionId = definition.GetProperty("id").GetGuid();
        var questionKey = definition.GetProperty("draft").GetProperty("fields")[0].GetProperty("key").GetString()!;
        var checkBody = CheckPayload(definition);

        using var checkResponse = await author.PostAsJsonAsync($"/api/forms/definitions/{definitionId}/publication-checks", checkBody, Ct);
        Assert.Equal(HttpStatusCode.OK, checkResponse.StatusCode);
        var checkedJson = await checkResponse.ReadJsonAsync();
        Assert.True(checkedJson.GetProperty("canAccept").GetBoolean());

        var acceptBody = checkBody.DeepClone().AsObject();
        acceptBody["requestId"] = Guid.NewGuid().ToString();
        acceptBody["checkToken"] = checkedJson.GetProperty("checkToken").GetString();
        using var acceptResponse = await author.PostAsJsonAsync($"/api/forms/definitions/{definitionId}/publications", acceptBody, Ct);
        Assert.Equal(HttpStatusCode.Accepted, acceptResponse.StatusCode);
        var receipt = await acceptResponse.ReadJsonAsync();
        var recoveryPath = receipt.GetProperty("recoveryPath").GetString()!;
        var versionId = receipt.GetProperty("versionId").GetGuid();

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (true)
        {
            using var status = await author.GetAsync(recoveryPath, timeout.Token);
            if ((await status.ReadJsonAsync()).GetProperty("state").GetString() == "Published")
            {
                break;
            }

            await Task.Delay(50, timeout.Token);
        }

        return (definitionId, versionId, questionKey);
    }

    private static JsonObject CheckPayload(System.Text.Json.JsonElement definition)
    {
        var payload = JsonNode.Parse(definition.GetRawText())!.AsObject();
        payload.Remove("id");
        payload.Remove("prefixLocked");
        payload.Remove("revision");
        payload.Remove("offerWhen");
        payload["expectedRevision"] = definition.GetProperty("revision").GetInt64();
        var fields = payload["draft"]!["fields"]!.AsArray();
        for (var index = 0; index < fields.Count; index++)
        {
            fields[index]!["localId"] = "f" + index;
            fields[index]!.AsObject().Remove("key");
            fields[index]!.AsObject().Remove("replacesFieldId");
        }

        return payload;
    }

    private static async Task<(WhatsAppFlowSession Session, string FlowToken)> SendFormSessionAsync(
        IServiceProvider root,
        HttpClient author,
        Guid contactId,
        Guid definitionId,
        Guid versionId,
        CapturingFormSendCloud cloud)
    {
        using var forms = await author.GetAsync($"/api/whatsapp/chats/{contactId}/forms", Ct);
        Assert.Equal(HttpStatusCode.OK, forms.StatusCode);
        var formsJson = await forms.ReadJsonAsync();
        var recipientContextRevision = formsJson.GetProperty("recipientContextRevision").GetString()!;

        using var sent = await author.PostAsJsonAsync(
            $"/api/whatsapp/chats/{contactId}/form-messages",
            new
            {
                requestId = Guid.NewGuid(),
                definitionId,
                versionId,
                expectedModeRevision = 0,
                expectedRecipientContextRevision = recipientContextRevision,
                message = (string?)null,
            },
            Ct);
        Assert.Equal(HttpStatusCode.Accepted, sent.StatusCode);

        var flowToken = await cloud.WaitForFlowTokenAsync(Promptly, Ct);
        await using var scope = root.CreateAsyncScope();
        var session = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .Set<WhatsAppFlowSession>()
            .AsNoTracking()
            .SingleAsync(s => s.ContactId == contactId && s.VersionId == versionId, Ct);
        return (session, flowToken);
    }

    private static async Task PostSignedFlowReplyAsync(IsolatedApi api, string waId, string flowToken, string questionKey, DateTime receivedAtUtc)
    {
        var responsePayload = new JsonObject
        {
            ["flow_token"] = flowToken,
            [questionKey] = "Respuesta",
        };
        var inbound = MetaWebhook.Text(MetaWebhook.UniqueWaMessageId(), waId, null, receivedAtUtc, "ignored");
        inbound.Remove("text");
        inbound["type"] = "interactive";
        inbound["interactive"] = new JsonObject
        {
            ["type"] = "nfm_reply",
            ["nfm_reply"] = new JsonObject
            {
                ["name"] = "flow",
                ["body"] = "Sent",
                ["response_json"] = responsePayload.ToJsonString(),
            },
        };
        var body = MetaWebhook.Build(contacts: [MetaWebhook.Contact(waId, null, "Destinatario")], messages: [inbound]);

        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/webhooks/whatsapp", UriKind.Relative))
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));
        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<DateTimeOffset> WaitForScheduledDeprecationAsync(IServiceProvider root)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (true)
        {
            await using var scope = root.CreateAsyncScope();
            var rows = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database
                .SqlQueryRaw<DateTimeOffset>("""
                    SELECT execution_time AS "Value" FROM wolverine.wolverine_incoming_envelopes
                    WHERE status = 'Scheduled' AND message_type LIKE '%WhatsAppFlowDeprecationsPending%'
                    ORDER BY execution_time DESC
                    """)
                .ToListAsync(timeout.Token);
            if (rows.Count > 0)
            {
                return rows[0];
            }

            await Task.Delay(50, timeout.Token);
        }
    }

    private static async Task WaitForDeprecatedAsync(IServiceProvider root, Guid versionId)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (true)
        {
            await using var scope = root.CreateAsyncScope();
            var binding = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .Set<WhatsAppFlowBinding>()
                .AsNoTracking()
                .SingleOrDefaultAsync(b => b.VersionId == versionId, timeout.Token);
            if (binding is { DeprecationState: WhatsAppFlowDeprecationState.Deprecated, DeprecatedAtUtc: not null })
            {
                return;
            }

            await Task.Delay(50, timeout.Token);
        }
    }

    private sealed class ClockAdvancingFlowProcessor(WhatsAppFlowProcessor inner, TimeProvider clock) : IWhatsAppFlowProcessor
    {
        public async Task<bool> ProcessNextAsync(Guid? operationId, CancellationToken cancellationToken)
        {
            var progressed = await inner.ProcessNextAsync(operationId, cancellationToken);
            if (clock is FakeTimeProvider fake)
            {
                fake.Advance(TimeSpan.FromSeconds(16));
            }
            else
            {
                // On a real-clock host, clear the 15 s step cooldown between Create/Upload/Publish so publication finishes immediately.
                await ClearStepCooldownAsync(inner, cancellationToken);
            }

            return progressed;
        }

        private static async Task ClearStepCooldownAsync(WhatsAppFlowProcessor processor, CancellationToken cancellationToken)
        {
            var scopesField = typeof(WhatsAppFlowProcessor).GetField("<scopes>P", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            if (scopesField?.GetValue(processor) is not IServiceScopeFactory scopes)
            {
                return;
            }

            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.ExecuteSqlRawAsync(
                """UPDATE "WhatsAppFlowOperations" SET "NextCheckAtUtc" = NULL WHERE NOT "Completed" AND "NextCheckAtUtc" IS NOT NULL""",
                cancellationToken);
        }
    }

    private sealed class CapturingFormSendCloud : IWhatsAppCloudClient
    {
        private readonly System.Threading.Channels.Channel<string> _tokens = System.Threading.Channels.Channel.CreateUnbounded<string>();

        public Task<WhatsAppSendResult> SendAsync(WhatsAppOutboundMessage message, CancellationToken cancellationToken)
        {
            if (message is WhatsAppFlowMessageResponse flow)
            {
                _tokens.Writer.TryWrite(flow.FlowToken);
            }

            return Task.FromResult(WhatsAppSendResult.Sent("wamid.flow." + Guid.NewGuid().ToString("N")));
        }

        public async Task<string> WaitForFlowTokenAsync(TimeSpan patience, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(patience);
            return await _tokens.Reader.ReadAsync(timeout.Token);
        }
    }

    private sealed class IsolatedApi(WebApplicationFactory<Program> api, string connection) : IAsyncDisposable
    {
        public IServiceProvider Services => api.Services;
        public HttpClient CreateClient() => api.CreateClient();

        public HttpClient CreateAuthenticatedClient(Guid actorId)
        {
            var client = api.CreateClient();
            client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, actorId.ToString());
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            await api.DisposeAsync();
            using (var pooled = new NpgsqlConnection(connection))
            {
                NpgsqlConnection.ClearPool(pooled);
            }

            var options = new DbContextOptionsBuilder<ApplicationDbContext>();
            options.UseNpgsql(connection);
            options.UseOpenIddict<Guid>();
            await using var db = new TestDbContext(options.Options);
            await db.Database.EnsureDeletedAsync(Ct);
        }
    }
}
