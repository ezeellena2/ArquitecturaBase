using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms.Documents;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;

/// <summary>
/// ADR 0050 (MW4, H12): publicar una versión con lectura de documentos o cerrar una operación de <c>forms-documents</c> publica
/// <see cref="FormDocumentRereadsPending"/> en su unidad de trabajo; un rollback no avisa; al arrancar se retoman las relecturas abiertas; y un
/// documento cuyo paso lanza 3 veces seguidas queda excluido de forma durable en PostgreSQL sin trabar el resto de la propuesta ni otros pedidos
/// de la misma persona.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class FormDocumentRereadsPendingTests(ApiFactory factory)
{
    private const string Proposals = "/api/forms/documents/form-proposals";
    private const string Drafts = "/api/forms/definitions/document-proposals";

    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(1);
    private static readonly string[] DesignerPermissions =
    [
        BusinessFormsPermissions.DocumentsRead,
        BusinessFormsPermissions.DocumentsReview,
        BusinessFormsPermissions.Read,
        BusinessFormsPermissions.Manage,
        BusinessFormsPermissions.CatalogsRead,
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Publishing_or_completing_an_extraction_wakes_the_reread_handler_while_rollback_does_not_and_scheduled_holds_are_deferred()
    {
        var probe = new RereadRoundProbe(null, TimeSpan.Zero, TimeSpan.FromMinutes(2));
        await using var api = await IsolatedProbeApiAsync(probe);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var rolledBack = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                scope.ServiceProvider.GetRequiredService<IFormPublicationRepository>().AddDocumentRereadNotice();
                return Task.FromResult(Result.Failure(UserErrors.NotFound));
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(rolledBack.IsFailure);
        }

        Assert.False(await probe.WaitForRoundsAsync(1, Silence, Ct));

        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                scope.ServiceProvider.GetRequiredService<IFormPublicationRepository>().AddDocumentRereadNotice();
                return Task.FromResult(Result.Success());
            }, CommitPolicy.OnSuccess, Ct);
        }

        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));

        await using (var scope = api.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
            {
                foreach (var signal in scope.ServiceProvider.GetServices<IAssistantOperationCompletionSignal>())
                {
                    await signal.NotifyAsync("forms-documents", Guid.NewGuid(), Guid.NewGuid(), ct);
                }

                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct);
        }

        Assert.True(await probe.WaitForRoundsAsync(2, Promptly, Ct));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while ((await ScheduledNoticesAsync(api.Services, timeout.Token)).Count == 0)
        {
            await Task.Delay(50, timeout.Token);
        }
    }

    [Fact]
    public async Task A_pending_document_reread_at_startup_gets_its_notice_when_the_api_starts()
    {
        var connection = factory.NewDatabaseConnectionString("form_reread_startup");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var nowUtc = factory.Clock.GetUtcNow().UtcDateTime;

        await using (var offline = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("BusinessForms:DocumentRereadWorker:ProcessInBackground", "false")))
        {
            await offline.Services.SeedDatabaseAsync(Ct);
            await SeedDueProposalAsync(offline.Services, nowUtc);
        }

        var probe = new RereadRoundProbe();
        var started = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("BusinessForms:DocumentRereadWorker:ProcessInBackground", "true")
            .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IFormDocumentRereadRoundService>(probe))));
        await using var isolated = new IsolatedApi(started, connection);
        _ = started.Server;
        Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
    }

    [Fact]
    public async Task A_document_that_throws_three_times_in_a_row_is_excluded_durably_via_rabbitmq_without_blocking_other_documents_or_proposals()
    {
        await using var scenario = await FormReceivedDocumentScenario.CreateAsync(factory, Ct, isolated: true);
        var designer = await scenario.PersonAsync("Dora Diseña", DesignerPermissions, Ct);
        var (firstProposalId, firstDefinitionId, firstDocuments) = await SeedPublishedProposalAsync(scenario, designer);
        var (secondProposalId, secondDefinitionId, _) = await SeedPublishedProposalAsync(scenario, designer);
        var poisonDocumentId = firstDocuments[0];
        var poisonThrows = 0;

        await using var workerHost = scenario.Host.WithWebHostBuilder(builder => builder
            .UseSetting("BusinessForms:DocumentRereadWorker:ProcessInBackground", "true")
            .ConfigureTestServices(services =>
            {
                var descriptor = services.Single(d => d.ServiceType == typeof(IFormReceivedDocumentExtractionService));
                services.RemoveAll<IFormReceivedDocumentExtractionService>();
                services.AddScoped<IFormReceivedDocumentExtractionService>(sp =>
                {
                    var inner = (IFormReceivedDocumentExtractionService)ActivatorUtilities.CreateInstance(sp, descriptor.ImplementationType!);
                    return new PoisonDocumentExtractionDecorator(inner, poisonDocumentId, () => Interlocked.Increment(ref poisonThrows));
                });
            }));

        _ = workerHost.Server;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        var scheduledNotices = new HashSet<Guid>();
        var observedScheduledHold = false;
        FormDocumentProposal? first = null;
        FormDocumentProposal? second = null;
        try
        {
            while (true)
            {
                var notices = await ScheduledNoticesAsync(workerHost.Services, timeout.Token);
                var proposals = await scenario.DbAsync(db => db.Set<FormDocumentProposal>().AsNoTracking()
                    .Where(proposal => proposal.Id == firstProposalId || proposal.Id == secondProposalId).ToListAsync(timeout.Token));
                first = proposals.Single(proposal => proposal.Id == firstProposalId);
                second = proposals.Single(proposal => proposal.Id == secondProposalId);
                if (first.RereadVersionId is not null && first.PendingRereadIds.Length == 0
                    && second.RereadVersionId is not null && second.PendingRereadIds.Length == 0)
                {
                    Assert.True(observedScheduledHold);
                    Assert.Null(first.RereadThrowIds);
                    Assert.Null(first.RereadAfterUtc);
                    break;
                }

                var previousCount = scheduledNotices.Count;
                scheduledNotices.UnionWith(notices);
                var nextHold = proposals.Min(proposal => proposal.RereadAfterUtc);
                if (scheduledNotices.Count > previousCount && nextHold is { } dueUtc)
                {
                    observedScheduledHold = true;
                    // El reloj de negocio es simulado. Cada aviso durable habilita un solo avance y una sola vuelta.
                    var wait = dueUtc - factory.Clock.GetUtcNow().UtcDateTime;
                    if (wait > TimeSpan.Zero)
                    {
                        factory.Clock.Advance(wait);
                    }

                    await using var scope = workerHost.Services.CreateAsyncScope();
                    await scope.ServiceProvider.GetRequiredService<StartupSignal>()
                        .PublishAsync(new FormDocumentRereadsPending());
                }

                await Task.Delay(50, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            Assert.Fail($"Rereads did not finish. Clock: {factory.Clock.GetUtcNow():O}; notices: {scheduledNotices.Count}; "
                + $"poison throws: {Volatile.Read(ref poisonThrows)}; engine submissions: {scenario.Engine.Submitted.Count}. "
                + $"First proposal: {RereadState(first)}. Second proposal: {RereadState(second)}.");
        }

        Assert.Equal(FormDocumentRereadProcessor.MaxThrows, Volatile.Read(ref poisonThrows));
        var firstRereads = scenario.Engine.Submitted
            .Where(op => op.Context.FocusDefinitionId == firstDefinitionId)
            .Select(op => op.Context.ChannelConversationId!.Value)
            .ToArray();
        var secondRereads = scenario.Engine.Submitted
            .Where(op => op.Context.FocusDefinitionId == secondDefinitionId)
            .Select(op => op.Context.ChannelConversationId!.Value)
            .ToArray();
        Assert.DoesNotContain(poisonDocumentId, firstRereads);
        Assert.Equal(firstDocuments.Skip(1).Order(), firstRereads.Order());
        Assert.Equal(3, secondRereads.Length);
    }

    [Fact]
    public async Task Startup_drains_more_than_one_batch_of_completed_extractions_without_orphaning_the_remainder()
    {
        await using var scenario = await FormReceivedDocumentScenario.CreateAsync(factory, Ct, isolated: true);
        var designer = await scenario.PersonAsync("Dora Lote", DesignerPermissions, Ct);
        await scenario.ScopeAsync(async services =>
        {
            await FormSettingsTestData.SaveAsync(services, Ct, dailyRereadsPerAsker: 50);
            return 0;
        });

        var (_, firstDef, firstDocs) = await SeedPublishedProposalAsync(scenario, designer, documentCount: 15);
        var (_, secondDef, secondDocs) = await SeedPublishedProposalAsync(scenario, designer, documentCount: 10);
        var allDocs = firstDocs.Concat(secondDocs).ToArray();
        Assert.Equal(25, allDocs.Length);

        var processor = scenario.Host.Services.GetRequiredService<FormDocumentRereadProcessor>();
        await processor.ProcessDueAsync(Ct);
        await AssertPendingExtractionIndexAsync(scenario, allDocs);
        var provenance = new AssistantOperationProvenance(
            "fictitious-profile", 1, "capabilities-v1", 1, factory.Clock.GetUtcNow().UtcDateTime, "forms-documents");
        foreach (var submitted in scenario.Engine.Submitted.Where(op => op.Context.FocusDefinitionId == firstDef || op.Context.FocusDefinitionId == secondDef))
        {
            scenario.Engine.Complete(designer, new(submitted.RequestId, "failed", null, provenance, "Ai.Assistant.Failed"));
        }

        await using var workerHost = scenario.Host.WithWebHostBuilder(builder => builder
            .UseSetting("BusinessForms:DocumentRereadWorker:ProcessInBackground", "true"));
        _ = workerHost.Server;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (true)
        {
            var remaining = await scenario.DbAsync(db => db.Set<FormReceivedDocument>().AsNoTracking()
                .CountAsync(d => allDocs.Contains(d.Id) && d.ExtractionRequestId != null, timeout.Token));
            if (remaining == 0)
            {
                break;
            }

            await Task.Delay(50, timeout.Token);
        }
    }

    private Task<bool> AssertPendingExtractionIndexAsync(FormReceivedDocumentScenario scenario, Guid[] expected) => scenario.ScopeAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        var receivedAtUtc = factory.Clock.GetUtcNow().UtcDateTime;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "FormReceivedDocuments" ("Id", "ChannelId", "SourceId", "SenderUserId", "ReceivedAtUtc", "FileName", "MediaType",
                "State", "SearchText", "NotSendable", "DeleteAfterUtc", "Revision", "CreatedAtUtc")
            SELECT gen_random_uuid(), 'plan-test', n::text, {scenario.Sender}, {receivedAtUtc}, 'older.pdf', 'application/pdf',
                'Unclassified', '', FALSE, {receivedAtUtc.AddDays(90)}, 1, {receivedAtUtc}
            FROM generate_series(1, 4000) AS n;
            """, Ct);

        CapturedSqlCommand command;
        using (var capture = factory.CaptureSqlCommands())
        {
            var reader = services.GetRequiredService<IFormDocumentProposalReader>();
            var pending = await reader.ListRereadingDocumentIdsAsync(5, Ct);
            Assert.Equal(5, pending.Count);
            Assert.All(pending, id => Assert.Contains(id, expected));
            command = Assert.Single(capture.Commands);
        }

        await ExplainPlanAssert.AssertNoSeqScanAsync(db, command, "FormReceivedDocuments", Ct);
        return true;
    });

    [Fact]
    public async Task A_deferred_proposal_whose_form_was_deactivated_does_not_block_a_newly_published_proposal_of_the_same_designer()
    {
        await using var scenario = await FormReceivedDocumentScenario.CreateAsync(factory, Ct, isolated: true);
        var designer = await scenario.PersonAsync("Dora Baja", DesignerPermissions, Ct);
        var (firstProposalId, firstDefinitionId, _) = await SeedPublishedProposalAsync(scenario, designer);

        scenario.Engine.SubmitFailure = Error.TooManyRequests(
            "Ai.Assistant.QuotaExceeded",
            "Quota exceeded.",
            new Dictionary<string, object?> { ["retryAfter"] = 3600 });
        var processor = scenario.Host.Services.GetRequiredService<FormDocumentRereadProcessor>();
        await processor.ProcessDueAsync(Ct);
        scenario.Engine.SubmitFailure = null;

        await scenario.DbAsync(async db =>
        {
            var definition = await db.Set<BusinessFormDefinition>().SingleAsync(d => d.Id == firstDefinitionId, Ct);
            Assert.True(definition.Deactivate(definition.Revision, scenario.Publisher, factory.Clock.GetUtcNow().UtcDateTime).IsSuccess);
            await db.SaveChangesAsync(Ct);
            return 0;
        });

        var (secondProposalId, secondDefinitionId, secondDocs) = await SeedPublishedProposalAsync(scenario, designer);
        await processor.ProcessDueAsync(Ct);

        var firstAfter = await scenario.DbAsync(db => db.Set<FormDocumentProposal>().AsNoTracking().SingleAsync(p => p.Id == firstProposalId, Ct));
        var secondAfter = await scenario.DbAsync(db => db.Set<FormDocumentProposal>().AsNoTracking().SingleAsync(p => p.Id == secondProposalId, Ct));
        Assert.Equal(3, firstAfter.PendingRereadIds.Length);
        Assert.Empty(secondAfter.PendingRereadIds);
        var secondRereads = scenario.Engine.Submitted
            .Where(op => op.Context.FocusDefinitionId == secondDefinitionId)
            .Select(op => op.Context.ChannelConversationId!.Value)
            .ToArray();
        Assert.Equal(secondDocs.Order(), secondRereads.Order());
    }

    private async Task<IsolatedApi> IsolatedProbeApiAsync(RereadRoundProbe probe)
    {
        var connection = factory.NewDatabaseConnectionString("form_reread_pending");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("BusinessForms:DocumentRereadWorker:ProcessInBackground", "true")
            .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IFormDocumentRereadRoundService>(probe))));
        await api.Services.SeedDatabaseAsync(Ct);
        var startup = api.Services.GetServices<IHostedService>().OfType<FormDocumentRereadStartup>().Single();
        await (startup.ExecuteTask ?? Task.CompletedTask).WaitAsync(Promptly, Ct);
        return new IsolatedApi(api, connection);
    }

    private static async Task SeedDueProposalAsync(IServiceProvider root, DateTime nowUtc)
    {
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var uow = services.GetRequiredService<IUnitOfWork>();
        var db = services.GetRequiredService<ApplicationDbContext>();
        BusinessFormDefinition definition = null!;
        BusinessFormVersion version = null!;
        BusinessFormPublicationOperation operation = null!;
        long fence = 0;

        await uow.ExecuteInTransactionAsync(async ct =>
        {
            var role = "reread-seed-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, [BusinessFormsPermissions.Publish], ct);
            var publisher = await services.GetRequiredService<IUserRepository>()
                .CreateAsync(Email.Create(role + "@example.test").Value, null, false, "Publicador", "es", ct);
            await services.GetRequiredService<IUserRepository>().SetRolesAsync(publisher.Id, [role], ct);

            definition = BusinessFormDefinition.Create();
            const string readingJson = """{"enabled":true,"recognition":"Ticket"}""";
            definition.SetDraft(1, "F", "{\"es\":\"F\"}", "RD" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
                "es", "{\"es\":\"Enviar\"}", "{\"format\":1,\"fields\":[]}", 0, creating: true, appOnly: false, documentReadingJson: readingJson);
            definition.LockPrefix();
            version = BusinessFormVersion.Create(definition.Id, 1, "hash");
            version.SealSchema("{\"format\":1,\"questions\":[]}");
            version.SealPresentation("{\"es\":\"F\"}", "{\"es\":\"Enviar\"}", "es", 0);
            version.SealPublishedCultures(["es"]);
            version.SealDocumentReading(readingJson);
            operation = BusinessFormPublicationOperation.Accept(
                definition.Id, version.Id, publisher.Id, Guid.NewGuid(), 1, 1, null, [1, 2, 3], nowUtc);
            fence = operation.Reserve(nowUtc, TimeSpan.FromMinutes(2)).Value;
            operation.RecordChannelResult(fence, nowUtc, "Published", "Activation");

            var proposal = FormDocumentProposal.Request(Guid.NewGuid(), publisher.Id, "es", "UTC", null, [Guid.NewGuid()], nowUtc).Value;
            proposal.Draft(definition.Id, Guid.NewGuid());

            db.Set<BusinessFormDefinition>().Add(definition);
            db.Set<BusinessFormVersion>().Add(version);
            db.Set<BusinessFormPublicationOperation>().Add(operation);
            db.Set<FormDocumentProposal>().Add(proposal);
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);

        await uow.ExecuteInTransactionAsync(_ =>
        {
            definition.ActivateVersion(null, version.Id);
            operation.Complete(fence, nowUtc);
            return Task.FromResult(Result.Success());
        }, CommitPolicy.OnSuccess, Ct);
    }

    private async Task<(Guid ProposalId, Guid DefinitionId, Guid[] DocumentIds)> SeedPublishedProposalAsync(
        FormReceivedDocumentScenario scenario,
        Guid designer,
        int documentCount = 3)
    {
        var topicName = "tickets " + new string([.. Guid.NewGuid().ToString("N").Where(char.IsAsciiLetter).Take(8)]);
        var docs = new List<Guid>();
        for (var index = 0; index < documentCount; index++)
        {
            var proposal = FormReceivedDocumentScenario.Proposal([scenario.Form], scenario.Sender, "sure",
                form => [(form.AmountId, "decimal", "150000", false), (form.OperationId, "shortText", "778899", false)]);
            var sent = await scenario.SendAsync(Ct,
                proposal: proposal with { Payload = ((FormDocumentEntryProposal)proposal.Payload) with { DocumentType = topicName } });
            var chosen = await scenario.PortAsync(port => port.ChooseOtherAsync(new(
                sent.Id, FormReceivedDocumentScenario.Channel, sent.Request.SourceId, scenario.Sender, "es",
                scenario.Factory.Clock.GetUtcNow().UtcDateTime), Ct));
            Assert.Equal(StructuredDocumentChoiceState.Recorded, chosen);
            docs.Add(sent.Id);
        }

        await scenario.DbAsync(async db =>
        {
            var unreviewed = await db.Set<BusinessFormMissingTopic>().Where(v => v.Name == topicName && v.ReviewedAtUtc == null).ToListAsync(Ct);
            foreach (var topic in unreviewed)
            {
                Assert.True(topic.Review(topic.Revision, scenario.Reviewer, scenario.Factory.Clock.GetUtcNow().UtcDateTime).IsSuccess);
            }

            await db.SaveChangesAsync(Ct);
            return 0;
        });

        using var client = scenario.Client(designer);
        using var page = await client.PostAsJsonAsync("/api/forms/documents/search", new { senderUserIds = new[] { scenario.Sender } }, Ct);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var topicId = (await page.ReadJsonAsync()).GetProperty("groups").EnumerateArray()
            .Single(g => g.GetProperty("topic").GetProperty("name").GetString() == topicName)
            .GetProperty("topic").GetProperty("id").GetGuid();

        var requestId = Guid.NewGuid();
        using (var asked = await client.PostAsJsonAsync(Proposals, new { requestId, topicId }, Ct))
        {
            Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        }

        var observed = new AssistantObservedProposal(
            Guid.CreateVersion7(),
            Guid.CreateVersion7(),
            FormDocumentAuthoringPolicy.ProposeForm,
            new FormAuthoringDocumentFormProposal(
                "es",
                "Tickets de combustible",
                "TCB",
                "Cargar ticket",
                [
                    new("Monto", "number", true, [], null, "150000"),
                    new("Operación", "shortText", false, [], null, "778899"),
                    new("Comprobante", "document", false, [], null, null),
                ],
                new("Un comprobante de pago."),
                null), AssistantCapabilityRole.Authoring);
        var provenance = new AssistantOperationProvenance(
            "fictitious-profile", 1, "capabilities-v1", 1, factory.Clock.GetUtcNow().UtcDateTime, "forms-documents");
        scenario.Engine.Complete(designer, new(requestId, "completed", observed, provenance, null) { Proposals = [observed] });

        var letters = new string([.. Guid.NewGuid().ToString("N").Where(char.IsAsciiLetter).Take(8)]);
        using var created = await client.PostAsJsonAsync(Drafts, new
        {
            requestId,
            proposalId = observed.Id,
            name = "Tickets " + letters,
            prefix = "T" + letters.ToUpperInvariant(),
            submitLabel = "Cargar ticket",
            recognition = "Un comprobante de pago.",
            questions = new object[]
            {
                new { label = "Monto", type = "number", required = true, options = Array.Empty<string>(), catalogId = (Guid?)null },
            },
        }, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var definitionId = (await created.ReadJsonAsync()).GetProperty("definitionId").GetGuid();

        await scenario.DbAsync(async db =>
        {
            var definition = await db.Set<BusinessFormDefinition>().SingleAsync(v => v.Id == definitionId, Ct);
            var schema = JsonSerializer.Deserialize<FormQuestionSchema>(definition.SchemaJson, JsonSerializerOptions.Web)!;
            foreach (var field in schema.Fields)
            {
                db.Set<BusinessFormField>().Add(BusinessFormField.Register(field.FieldId, definitionId, field.Key, field.Type));
            }

            await db.SaveChangesAsync(Ct);
            var version = BusinessFormVersion.Create(definitionId, 1, "documents-proposal");
            version.SealSchema(JsonSerializer.Serialize(new FormVersionSchema(1, schema.Fields), JsonSerializerOptions.Web));
            version.SealPresentation(definition.NameJson, definition.SubmitLabelJson, definition.Culture, schema.Fields.Count);
            version.SealDocumentReading(definition.DocumentReadingJson!);
            db.Set<BusinessFormVersion>().Add(version);
            db.Set<BusinessFormPublicationOperation>().Add(FormPublishedVersionFixture.Create(scenario.Factory, definition, version, scenario.Publisher, ["es"]));
            Assert.True(definition.ActivateVersion(null, version.Id).IsSuccess);
            await db.SaveChangesAsync(Ct);
            return 0;
        });

        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        var storedProposal = await scenario.DbAsync(db => db.Set<FormDocumentProposal>().AsNoTracking()
            .SingleAsync(v => v.DefinitionId == definitionId, Ct));
        return (storedProposal.Id, definitionId, storedProposal.DocumentIds);
    }

    private static async Task<IReadOnlyList<Guid>> ScheduledNoticesAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database
            .SqlQueryRaw<Guid>("""
                SELECT id AS "Value" FROM dispatch.events
                WHERE queue = 'form-document-rereads' AND attempt = 0 AND completed_at IS NULL AND published_at IS NOT NULL
                    AND due_at > statement_timestamp()
                """)
            .ToListAsync(cancellationToken);
    }

    private static string RereadState(FormDocumentProposal? proposal) => proposal is null ? "unobserved"
        : $"version={proposal.RereadVersionId}; pending={proposal.PendingRereadIds.Length}; "
            + $"recorded throws={proposal.RereadThrowIds?.Length ?? 0}; held until={proposal.RereadAfterUtc:O}; "
            + $"business day={proposal.RereadDay}; counted submissions={proposal.RereadsOnDay}";

    private sealed class PoisonDocumentExtractionDecorator(
        IFormReceivedDocumentExtractionService inner,
        Guid poisonDocumentId,
        Action onThrow)
        : IFormReceivedDocumentExtractionService
    {
        public Task<Result<FormReceivedDocumentExtractionResponse>> RequestAsync(
            Guid documentId,
            ChangeFormReceivedDocumentFormRequest request,
            CancellationToken cancellationToken) =>
            inner.RequestAsync(documentId, request, cancellationToken);

        public Task<Result<FormReceivedDocumentExtractionResponse>> GetAsync(
            Guid documentId,
            Guid requestId,
            CancellationToken cancellationToken) =>
            inner.GetAsync(documentId, requestId, cancellationToken);

        public Task<Result<FormReceivedDocumentExtractionResponse>> ApplyAsync(Guid documentId, CancellationToken cancellationToken) =>
            inner.ApplyAsync(documentId, cancellationToken);

        public Task<Result<FormReceivedDocumentExtractionResponse>> RereadAsync(
            FormReceivedDocumentRereadRequest request,
            CancellationToken cancellationToken)
        {
            if (request.DocumentId == poisonDocumentId)
            {
                onThrow();
                throw new InvalidOperationException("Unrecoverable poison document during reread.");
            }

            return inner.RereadAsync(request, cancellationToken);
        }
    }

    private sealed class IsolatedApi(WebApplicationFactory<Program> api, string connection) : IAsyncDisposable
    {
        public IServiceProvider Services => api.Services;

        public async ValueTask DisposeAsync()
        {
            await api.DisposeAsync();
            using (var pooled = new Npgsql.NpgsqlConnection(connection))
            {
                Npgsql.NpgsqlConnection.ClearPool(pooled);
            }

            var options = new DbContextOptionsBuilder<ApplicationDbContext>();
            options.UseNpgsql(connection);
            options.UseOpenIddict<Guid>();
            await using var db = new TestFeatures.TestDbContext(options.Options);
            await db.Database.EnsureDeletedAsync(Ct);
        }
    }

    private sealed class RereadRoundProbe(params TimeSpan?[] answers) : IFormDocumentRereadRoundService
    {
        private readonly ConcurrentQueue<TimeSpan?> _answers = new(answers);
        private readonly Channel<int> _rounds = Channel.CreateUnbounded<int>();
        private int _count;

        public Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
        {
            var round = Interlocked.Increment(ref _count);
            var answer = _answers.TryDequeue(out var next) ? next : null;
            _rounds.Writer.TryWrite(round);
            return Task.FromResult(answer);
        }

        public async Task<bool> WaitForRoundsAsync(int count, TimeSpan patience, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(patience);
            try
            {
                for (var round = 0; round < count; round++)
                {
                    await _rounds.Reader.ReadAsync(timeout.Token);
                }

                return true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return false;
            }
        }
    }
}
