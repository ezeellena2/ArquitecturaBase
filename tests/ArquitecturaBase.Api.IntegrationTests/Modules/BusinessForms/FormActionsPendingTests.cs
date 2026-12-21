using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Emails;
using ArquitecturaBase.Application.Models.Files;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;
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
/// ADR 0050 (MW4): crear o reactivar una acción de formulario publica <see cref="FormActionsPending"/> en su unidad de trabajo; una vuelta
/// con dependientes listos corre la siguiente enseguida y las consultas futuras quedan programadas; al arrancar una copia retoma lo pendiente;
/// y una captura seguida de aprobación ejecuta su cadena (<c>DependsOnRunId</c>) en orden estricto sin duplicar el blob del PDF, el correo de
/// la copia ni los avisos por destinatario.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class FormActionsPendingTests(ApiFactory factory)
{
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_committed_action_run_wakes_the_handler_while_rollback_does_not_and_scheduled_consults_are_deferred()
    {
        var probe = new ActionRoundProbe(TimeSpan.Zero, TimeSpan.FromMinutes(10));
        await using var api = await IsolatedProbeApiAsync(probe);
        var nowUtc = factory.Clock.GetUtcNow().UtcDateTime;

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var rolledBack = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                var run = BusinessFormActionRun.Create(
                    Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
                    "Received", "NotifyAuthor", 0, null, "{}", true, nowUtc);
                scope.ServiceProvider.GetRequiredService<IFormActionRunRepository>().Add(run);
                return Task.FromResult(Result.Failure(UserErrors.NotFound));
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(rolledBack.IsFailure);
        }

        Assert.False(await probe.WaitForRoundsAsync(1, Silence, Ct));

        await SeedWaitingRunAsync(api.Services, nowUtc);

        Assert.True(await probe.WaitForRoundsAsync(2, Promptly, Ct));
        await DispatchProbe.WaitForScheduledAsync(api.Services, "form-actions", Promptly, Ct);
    }

    [Fact]
    public async Task A_waiting_action_run_at_startup_gets_its_notice_when_the_api_starts()
    {
        var connection = factory.NewDatabaseConnectionString("form_act_startup");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var nowUtc = factory.Clock.GetUtcNow().UtcDateTime;

        await using (var offline = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("BusinessForms:ActionWorker:ProcessInBackground", "false")))
        {
            await offline.Services.SeedDatabaseAsync(Ct);
            await SeedWaitingRunAsync(offline.Services, nowUtc, offlineCount: 1);
        }

        var probe = new ActionRoundProbe();
        await using var started = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("BusinessForms:ActionWorker:ProcessInBackground", "true")
            .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IFormActionRoundService>(probe))));
        try
        {
            _ = started.Server;
            Assert.True(await probe.WaitForRoundsAsync(1, Promptly, Ct));
        }
        finally
        {
            await using var scope = started.Services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.EnsureDeletedAsync(Ct);
        }
    }

    [Theory]
    [InlineData(100)]
    [InlineData(101)]
    public async Task Rabbit_reactivation_drains_a_full_page_and_the_last_action_with_a_single_startup_signal(int count)
    {
        var database = factory.NewDatabaseConnectionString("form_wake");
        try
        {
            await ApiFactory.CreateSchemaAsync(database, Ct);
            await using (var offline = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", database)
                .UseSetting("BusinessForms:ActionWorker:ProcessInBackground", "false")))
            {
                await offline.Services.SeedDatabaseAsync(Ct);
                await SeedWaitingRunAsync(offline.Services, factory.Clock.GetUtcNow().UtcDateTime, count);
            }

            var effects = new CountingFormEffects();
            await using var reader = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", database)
                .UseSetting("BusinessForms:ActionWorker:ProcessInBackground", "true")
                .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IFormActionEffectService>(effects))));
            await using var scope = reader.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(90));
            while (await db.Set<BusinessFormActionRun>().CountAsync(run => run.State == FormActionRunState.Completed, timeout.Token) != count)
                await Task.Delay(150, timeout.Token);

            var ids = await db.Set<BusinessFormActionRun>().Select(run => run.Id).ToListAsync(Ct);
            Assert.Equal(ids.Order(), effects.Ids.Order());
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }

    [Fact]
    public async Task Capture_and_approval_execute_their_dependent_action_chains_in_order_without_duplicating_pdf_email_or_whatsapp()
    {
        var store = new CountingFileStore();
        var emails = new CapturingEmails();
        var channel = new CapturingFormActionChannel();
        var issuer = new TestRecordIssuer();

        var connection = factory.NewDatabaseConnectionString("form_act_chain");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var rawApi = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("BusinessForms:ActionWorker:ProcessInBackground", "true")
            .UseSetting("Email:ProcessInBackground", "true")
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IPrivateFileStore>();
                services.AddSingleton<IPrivateFileStore>(store);
                services.RemoveAll<IEmailSender>();
                services.AddSingleton<IEmailSender>(emails);
                services.RemoveAll<IStructuredRecordActionChannel>();
                services.AddSingleton<IStructuredRecordActionChannel>(channel);
                services.RemoveAll<IStructuredRecordIssuer>();
                services.AddSingleton<IStructuredRecordIssuer>(issuer);
            }));
        await rawApi.Services.SeedDatabaseAsync(Ct);
        await using var api = new IsolatedApi(rawApi);

        var actors = await SeedActorsAsync(api.Services);
        channel.Reachable.Add(actors.AuthorId);
        channel.Reachable.Add(actors.ApproverAId);
        channel.Reachable.Add(actors.ApproverBId);

        using var designer = api.CreateAuthenticatedClient(actors.DesignerId);
        var form = await CreateAndPublishAppFormAsync(designer);

        var pdfDesign = new FormPdfDesign(
            new Dictionary<string, string> { ["es"] = "Constancia", ["en"] = "Receipt" },
            [form.AmountFieldId, form.CopyToFieldId],
            true,
            new Dictionary<string, string> { ["es"] = "Pie", ["en"] = "Footer" },
            true);
        using var designSaved = await designer.PostAsJsonAsync(
            $"/api/forms/definitions/{form.DefinitionId}/pdf-design",
            new { expectedRevision = 0, design = pdfDesign },
            Ct);
        Assert.Equal(HttpStatusCode.Created, designSaved.StatusCode);

        var receivedRule = new FormRule(Guid.NewGuid(), "Received", [],
        [
            new FormRuleAction(Guid.NewGuid(), "NotifyAuthor", null,
                new Dictionary<string, string> { ["es"] = "Recibimos {número}", ["en"] = "Received {number}" }, false),
            new FormRuleAction(Guid.NewGuid(), "RequestApproval", actors.ApproverRoleId, null, false),
        ]);
        var approvedRule = new FormRule(Guid.NewGuid(), "Approved", [],
        [
            new FormRuleAction(Guid.NewGuid(), "GeneratePdf", null, null, false),
            new FormRuleAction(Guid.NewGuid(), "IssueDocument", null, null, false, TestRecordIssuer.Key),
            new FormRuleAction(Guid.NewGuid(), "SendCopy", null,
                new Dictionary<string, string> { ["es"] = "Comprobante {result:test.issue.number}", ["en"] = "Voucher {result:test.issue.number}" }, false),
            new FormRuleAction(Guid.NewGuid(), "NotifyRole", actors.ApproverRoleId,
                new Dictionary<string, string> { ["es"] = "Emitido {result:test.issue.number}", ["en"] = "Issued {result:test.issue.number}" }, true),
        ]);

        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var definition = await db.Set<BusinessFormDefinition>().SingleAsync(item => item.Id == form.DefinitionId, Ct);
            var version = await db.Set<BusinessFormVersion>().SingleAsync(item => item.Id == form.VersionId, Ct);
            definition.RecordStandard(TestRecordIssuer.Key, 1, FormDraftPolicy.Serialize(new Dictionary<string, Guid>
            {
                ["first"] = form.AmountFieldId,
                ["copyTo"] = form.CopyToFieldId,
            }));
            var ruleSet = BusinessFormRuleSet.Create(
                definition.Id,
                1,
                "es",
                FormDraftPolicy.Serialize(new[] { receivedRule, approvedRule }),
                hasApproval: true,
                version.SchemaJson);
            db.Set<BusinessFormRuleSet>().Add(ruleSet);
            await db.SaveChangesAsync(Ct);
            definition.SetActiveRuleSetId(ruleSet.Id);
            await db.SaveChangesAsync(Ct);
        }

        byte[] fiscalPdf = [37, 80, 68, 70, 45, 49, 46, 55];
        var fiscalKey = $"test-issue/{Guid.NewGuid():N}.pdf";
        store.Put(fiscalKey, fiscalPdf);
        issuer.Next = new StructuredIssueResponse(
            StructuredIssueState.Issued,
            Result: new StructuredRecordResult(
                TestRecordIssuer.Key,
                new Dictionary<string, string> { ["es"] = "Factura C", ["en"] = "Invoice C" },
                [new("number", new Dictionary<string, string> { ["es"] = "Número", ["en"] = "Number" }, StructuredRecordResultField.Text, "00004-00000077")]),
            Document: new StructuredRecordActionDocument(
                fiscalKey,
                "Factura C 00004-00000077.pdf",
                "application/pdf",
                fiscalPdf.Length,
                Convert.ToHexStringLower(SHA256.HashData(fiscalPdf))));

        var copyAddress = $"cliente-{Guid.NewGuid():N}@example.test";
        Guid recordId;
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var capture = new StructuredRecordCaptureRequest(
                Guid.NewGuid(),
                form.DefinitionId,
                form.VersionId,
                actors.AuthorId,
                factory.Clock.GetUtcNow().UtcDateTime,
                new Dictionary<string, string>
                {
                    [form.AmountKey] = "150",
                    [form.CopyToKey] = copyAddress,
                });
            var captured = await scope.ServiceProvider.GetRequiredService<IBusinessFormRecordCaptureService>().CaptureAsync(capture, Ct);
            Assert.Equal("Completed", captured.State);
            recordId = captured.RecordId!.Value;
        }

        var openTask = await WaitForOpenTaskAsync(api.Services, recordId);
        var receivedRuns = await ListRunsAsync(api.Services, recordId, "Received");
        Assert.Equal(["NotifyAuthor", "RequestApproval"], receivedRuns.Select(r => r.Kind));
        Assert.All(receivedRuns, r => Assert.Equal(FormActionRunState.Completed, r.State));
        Assert.Equal(receivedRuns[0].Id, receivedRuns[1].DependsOnRunId);
        Assert.True(receivedRuns[0].CompletedAtUtc <= receivedRuns[1].CompletedAtUtc);
        Assert.Equal(0, store.WriteOnceCalls);

        using var approver = api.CreateAuthenticatedClient(actors.ApproverAId);
        using var approved = await approver.PostAsJsonAsync(
            $"/api/forms/approvals/{openTask.Id}/decisions",
            new { expectedRevision = openTask.Revision, decision = "Approved" },
            Ct);
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);

        var awaitingIssue = await WaitForAwaitingConfirmationAsync(api.Services, recordId);
        using var authorClient = api.CreateAuthenticatedClient(actors.AuthorId);
        using var confirmedIssue = await authorClient.PostAsJsonAsync(
            $"/api/forms/records/{recordId}/actions/{awaitingIssue.Id}/confirmation",
            new { issue = true },
            Ct);
        Assert.True(confirmedIssue.IsSuccessStatusCode, confirmedIssue.StatusCode.ToString());

        await WaitForCompletedRunsAsync(api.Services, recordId, "Approved", expectedCount: 4);
        var sentCopy = await emails.WaitForAsync(copyAddress, Promptly, Ct);
        var generatedPdfWritesAfterApproval = store.WriteOnceCalls;
        Assert.True(generatedPdfWritesAfterApproval is 1 or 2);

        // Un aviso extra no duplica el blob del PDF, ni la copia por correo, ni los avisos por destinatario.
        await using (var scope = api.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var previous = await db.Database.SqlQueryRaw<long>("""
                SELECT COALESCE(MAX(sequence), 0) AS "Value" FROM dispatch.events WHERE queue = 'form-actions'
                """).SingleAsync(Ct);
            await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new FormActionsPending());
            var notice = Assert.Single(await db.Database.SqlQuery<Guid>($"""
                SELECT id AS "Value" FROM dispatch.events
                WHERE queue = 'form-actions' AND sequence > {previous} AND attempt = 0
                """).ToListAsync(Ct));

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Promptly);
            while (!await db.Database.SqlQuery<bool>($"""
                SELECT completed_at IS NOT NULL AND failure IS NULL AS "Value"
                FROM dispatch.events WHERE id = {notice}
                """).SingleAsync(timeout.Token))
            {
                await Task.Delay(50, timeout.Token);
            }
            Assert.False(await db.Database.SqlQuery<bool>($"""
                SELECT EXISTS (SELECT FROM dispatch.events
                    WHERE queue = 'form-actions' AND sequence > {previous} AND attempt > 0) AS "Value"
                """).SingleAsync(Ct));
        }

        var approvedRuns = await ListRunsAsync(api.Services, recordId, "Approved");
        Assert.Equal(["GeneratePdf", "IssueDocument", "SendCopy", "NotifyRole"], approvedRuns.Select(r => r.Kind));
        Assert.Equal(approvedRuns[0].Id, approvedRuns[1].DependsOnRunId);
        Assert.Equal(approvedRuns[1].Id, approvedRuns[2].DependsOnRunId);
        Assert.Equal(approvedRuns[2].Id, approvedRuns[3].DependsOnRunId);
        Assert.True(approvedRuns[0].CompletedAtUtc <= approvedRuns[1].CompletedAtUtc);
        Assert.True(approvedRuns[1].CompletedAtUtc <= approvedRuns[2].CompletedAtUtc);
        Assert.True(approvedRuns[2].CompletedAtUtc <= approvedRuns[3].CompletedAtUtc);

        Assert.Equal(generatedPdfWritesAfterApproval, store.WriteOnceCalls);
        Assert.Equal(1, emails.CountFor(copyAddress));
        Assert.Equal("Factura C 00004-00000077.pdf", Assert.Single(sentCopy.Attachments!).Name);

        Assert.Single(channel.Messages, m => m.RunId == receivedRuns[0].Id && m.RecipientUserId == actors.AuthorId);
        Assert.Single(channel.Messages, m => m.RunId == approvedRuns[3].Id && m.RecipientUserId == actors.ApproverAId && m.Document?.StorageKey == fiscalKey);
        Assert.Single(channel.Messages, m => m.RunId == approvedRuns[3].Id && m.RecipientUserId == actors.ApproverBId && m.Document?.StorageKey == fiscalKey);
        Assert.Equal(2, channel.Messages.Count(m => m.RunId == approvedRuns[3].Id));
    }

    private async Task<IsolatedApi> IsolatedProbeApiAsync(ActionRoundProbe probe)
    {
        var connection = factory.NewDatabaseConnectionString("form_act_pending");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("BusinessForms:ActionWorker:ProcessInBackground", "true")
            .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IFormActionRoundService>(probe))));
        await api.Services.SeedDatabaseAsync(Ct);
        var startup = api.Services.GetServices<IHostedService>().OfType<FormActionStartup>().Single();
        await (startup.ExecuteTask ?? Task.CompletedTask).WaitAsync(Promptly, Ct);
        return new IsolatedApi(api);
    }

    private static async Task SeedWaitingRunAsync(IServiceProvider root, DateTime nowUtc, int? offlineCount = null)
    {
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var role = "act-seed-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, [BusinessFormsPermissions.Read], ct);
            var user = await services.GetRequiredService<IUserRepository>()
                .CreateAsync(Email.Create(role + "@example.test").Value, null, false, "Autor", "es", ct);

            var definition = BusinessFormDefinition.Create();
            definition.SetDraft(1, "F", "{\"es\":\"F\"}", "AS" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant(),
                "es", "{\"es\":\"Enviar\"}", "{\"format\":1}", 0, creating: true);
            var version = BusinessFormVersion.Create(definition.Id, 1, "hash");
            version.SealSchema("{\"format\":1,\"questions\":[]}");
            version.SealPresentation("{\"es\":\"F\"}", "{\"es\":\"Enviar\"}", "es", 0);
            version.SealPublishedCultures(["es"]);
            var ruleSet = BusinessFormRuleSet.Create(definition.Id, 1, "es", "[]", false, version.SchemaJson);
            var record = BusinessFormRecord.Create(definition.Id, version.Id, 1, user.Id, Guid.NewGuid(), nowUtc, "[]", ruleSet.Id);
            db.Set<BusinessFormDefinition>().Add(definition);
            db.Set<BusinessFormVersion>().Add(version);
            db.Set<BusinessFormRuleSet>().Add(ruleSet);
            db.Set<BusinessFormRecord>().Add(record);

            for (var index = 0; index < (offlineCount ?? 1); index++)
            {
                var run = BusinessFormActionRun.Create(
                    definition.Id, record.Id, ruleSet.Id, Guid.NewGuid(), Guid.NewGuid(),
                    "Received", "NotifyAuthor", index, null, "{}", true, nowUtc);
                // Datos heredados sin sobres. El único aviso de recuperación debe nacer al reactivar el módulo.
                if (offlineCount is not null) db.Set<BusinessFormActionRun>().Add(run);
                else services.GetRequiredService<IFormActionRunRepository>().Add(run);
            }
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);
    }

    private static async Task<(Guid DesignerId, Guid AuthorId, Guid ApproverAId, Guid ApproverBId, Guid ApproverRoleId)> SeedActorsAsync(IServiceProvider root)
    {
        await using var scope = root.CreateAsyncScope();
        var services = scope.ServiceProvider;
        Guid designerId = Guid.Empty;
        Guid authorId = Guid.Empty;
        Guid approverAId = Guid.Empty;
        Guid approverBId = Guid.Empty;
        Guid approverRoleId = Guid.Empty;

        await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async ct =>
        {
            var roles = services.GetRequiredService<IRoleRepository>();
            var users = services.GetRequiredService<IUserRepository>();

            var designerRole = "act-designer-" + Guid.NewGuid().ToString("N");
            await roles.CreateAsync(designerRole, null,
            [
                BusinessFormsPermissions.Read,
                BusinessFormsPermissions.Manage,
                BusinessFormsPermissions.Publish,
                BusinessFormsPermissions.RulesManage,
                BusinessFormsPermissions.RecordsRead,
            ], ct);
            var designer = await users.CreateAsync(Email.Create(designerRole + "@example.test").Value, null, false, "Diseñador", "es", ct);
            await users.SetRolesAsync(designer.Id, [designerRole], ct);
            designerId = designer.Id;

            var authorRole = "act-author-" + Guid.NewGuid().ToString("N");
            await roles.CreateAsync(authorRole, null, [BusinessFormsPermissions.RecordsCreate, BusinessFormsPermissions.RecordsRead], ct);
            var author = await users.CreateAsync(Email.Create(authorRole + "@example.test").Value, null, false, "Autor", "es", ct);
            await users.SetRolesAsync(author.Id, [authorRole], ct);
            authorId = author.Id;

            var approverRole = "act-approver-" + Guid.NewGuid().ToString("N");
            approverRoleId = await roles.CreateAsync(approverRole, null, [BusinessFormsPermissions.ApprovalsDecide, BusinessFormsPermissions.RecordsRead], ct);

            var approverA = await users.CreateAsync(Email.Create(approverRole + "-a@example.test").Value, null, false, "Aprobadora A", "es", ct);
            await users.SetRolesAsync(approverA.Id, [approverRole], ct);
            approverAId = approverA.Id;

            var approverB = await users.CreateAsync(Email.Create(approverRole + "-b@example.test").Value, null, false, "Aprobador B", "es", ct);
            await users.SetRolesAsync(approverB.Id, [approverRole], ct);
            approverBId = approverB.Id;

            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);

        return (designerId, authorId, approverAId, approverBId, approverRoleId);
    }

    private static async Task<(Guid DefinitionId, Guid VersionId, Guid AmountFieldId, string AmountKey, Guid CopyToFieldId, string CopyToKey)> CreateAndPublishAppFormAsync(HttpClient designer)
    {
        var payload = new JsonObject
        {
            ["requestId"] = Guid.NewGuid().ToString(),
            ["name"] = new JsonObject { ["es"] = "Cadena de acciones", ["en"] = "Action chain" },
            ["prefix"] = "AC" + Guid.NewGuid().ToString("N")[..6],
            ["draft"] = new JsonObject
            {
                ["format"] = 1,
                ["culture"] = "es",
                ["appOnly"] = true,
                ["submitLabel"] = new JsonObject { ["es"] = "Enviar", ["en"] = "Submit" },
                ["fields"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["localId"] = "amount",
                        ["type"] = "shortText",
                        ["label"] = new JsonObject { ["es"] = "Importe", ["en"] = "Amount" },
                        ["required"] = true,
                    },
                    new JsonObject
                    {
                        ["localId"] = "copy",
                        ["type"] = "shortText",
                        ["label"] = new JsonObject { ["es"] = "Correo copia", ["en"] = "Copy email" },
                        ["required"] = false,
                    },
                },
            },
        };

        using var created = await designer.PostAsJsonAsync("/api/forms/definitions", payload, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var saved = await created.ReadJsonAsync();
        var definition = saved.GetProperty("definition");
        var definitionId = definition.GetProperty("id").GetGuid();
        var fields = definition.GetProperty("draft").GetProperty("fields");
        var amountFieldId = fields[0].GetProperty("fieldId").GetGuid();
        var amountKey = fields[0].GetProperty("key").GetString()!;
        var copyToFieldId = fields[1].GetProperty("fieldId").GetGuid();
        var copyToKey = fields[1].GetProperty("key").GetString()!;

        var checkBody = JsonNode.Parse(definition.GetRawText())!.AsObject();
        checkBody.Remove("id");
        checkBody.Remove("prefixLocked"); checkBody.Remove("conversationProblems");
        checkBody.Remove("revision");
        checkBody.Remove("offerWhen");
        checkBody["expectedRevision"] = definition.GetProperty("revision").GetInt64();
        var checkFields = checkBody["draft"]!["fields"]!.AsArray();
        for (var i = 0; i < checkFields.Count; i++)
        {
            checkFields[i]!["localId"] = "f" + i;
            checkFields[i]!.AsObject().Remove("key");
            checkFields[i]!.AsObject().Remove("replacesFieldId");
        }

        using var checkedResponse = await designer.PostAsJsonAsync($"/api/forms/definitions/{definitionId}/publication-checks", checkBody, Ct);
        Assert.Equal(HttpStatusCode.OK, checkedResponse.StatusCode);
        var checkToken = (await checkedResponse.ReadJsonAsync()).GetProperty("checkToken").GetString();

        var acceptBody = checkBody.DeepClone().AsObject();
        acceptBody["requestId"] = Guid.NewGuid().ToString();
        acceptBody["checkToken"] = checkToken;
        using var accepted = await designer.PostAsJsonAsync($"/api/forms/definitions/{definitionId}/publications", acceptBody, Ct);
        Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
        var versionId = (await accepted.ReadJsonAsync()).GetProperty("versionId").GetGuid();

        return (definitionId, versionId, amountFieldId, amountKey, copyToFieldId, copyToKey);
    }

    private static async Task<BusinessFormTask> WaitForOpenTaskAsync(IServiceProvider root, Guid recordId)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (true)
        {
            await using var scope = root.CreateAsyncScope();
            var task = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .Set<BusinessFormTask>()
                .AsNoTracking()
                .SingleOrDefaultAsync(t => t.RecordId == recordId && t.State == FormTaskState.Open, timeout.Token);
            if (task is not null)
            {
                return task;
            }

            await Task.Delay(50, timeout.Token);
        }
    }

    private static async Task<BusinessFormActionRun> WaitForAwaitingConfirmationAsync(IServiceProvider root, Guid recordId)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (true)
        {
            await using var scope = root.CreateAsyncScope();
            var run = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                .Set<BusinessFormActionRun>()
                .AsNoTracking()
                .SingleOrDefaultAsync(r => r.RecordId == recordId && r.Kind == "IssueDocument"
                    && r.State == FormActionRunState.Uncertain && r.FailureCode == FormActionErrors.AwaitingConfirmation.Code, timeout.Token);
            if (run is not null)
            {
                return run;
            }

            await Task.Delay(50, timeout.Token);
        }
    }

    private static async Task WaitForCompletedRunsAsync(IServiceProvider root, Guid recordId, string eventName, int expectedCount)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (true)
        {
            var runs = await ListRunsAsync(root, recordId, eventName);
            if (runs.Count == expectedCount && runs.All(r => r.State == FormActionRunState.Completed))
            {
                return;
            }

            await Task.Delay(50, timeout.Token);
        }
    }

    private static async Task<List<BusinessFormActionRun>> ListRunsAsync(IServiceProvider root, Guid recordId, string eventName)
    {
        await using var scope = root.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .Set<BusinessFormActionRun>()
            .AsNoTracking()
            .Where(r => r.RecordId == recordId && r.Event == eventName)
            .OrderBy(r => r.Order)
            .ToListAsync(Ct);
    }

    private sealed class CountingFileStore : IPrivateFileStore
    {
        private readonly ConcurrentDictionary<string, byte[]> _content = new(StringComparer.Ordinal);
        private int _writeOnceCalls;

        public bool IsAvailable => true;
        public int WriteOnceCalls => Volatile.Read(ref _writeOnceCalls);

        public void Put(string key, byte[] bytes) => _content[key] = bytes.ToArray();

        public async Task<bool> WriteOnceAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _writeOnceCalls);
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            return _content.TryAdd(key, buffer.ToArray());
        }

        public async Task WriteAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            _content[key] = buffer.ToArray();
        }

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(_content.TryGetValue(key, out var bytes) ? new MemoryStream(bytes, false) : null);

        public Task<PrivateFileHeader?> ReadHeaderAsync(string key, int headerBytes, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task DeleteAsync(string key, CancellationToken cancellationToken)
        {
            _content.TryRemove(key, out _);
            return Task.CompletedTask;
        }

        public Task DeleteIfUnchangedAsync(string key, string version, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public async IAsyncEnumerable<PrivateFileObjectRow> ListAsync(DateTime olderThanUtc, [EnumeratorCancellation] CancellationToken cancellationToken)
        {
            await Task.CompletedTask;
            yield break;
        }
    }

    private sealed class CapturingEmails : IEmailSender
    {
        private readonly ConcurrentQueue<EmailMessage> _sent = new();
        private readonly Channel<EmailMessage> _arrivals = Channel.CreateUnbounded<EmailMessage>();

        public Task<EmailSendResult> SendAsync(EmailMessage message, CancellationToken cancellationToken)
        {
            _sent.Enqueue(message);
            _arrivals.Writer.TryWrite(message);
            return Task.FromResult(EmailSendResult.Sent("<msg-" + Guid.NewGuid().ToString("N") + "@example.test>"));
        }

        public int CountFor(string to) => _sent.Count(m => string.Equals(m.To, to, StringComparison.OrdinalIgnoreCase));

        public async Task<EmailMessage> WaitForAsync(string to, TimeSpan patience, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(patience);
            while (true)
            {
                var next = await _arrivals.Reader.ReadAsync(timeout.Token);
                if (string.Equals(next.To, to, StringComparison.OrdinalIgnoreCase))
                {
                    return next;
                }
            }
        }
    }

    private sealed class IsolatedApi(WebApplicationFactory<Program> api) : IAsyncDisposable
    {
        public IServiceProvider Services => api.Services;

        public HttpClient CreateAuthenticatedClient(Guid actorId)
        {
            var client = api.CreateClient();
            client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, actorId.ToString());
            return client;
        }

        public async ValueTask DisposeAsync()
        {
            string database;
            await using (var scope = api.Services.CreateAsyncScope())
            {
                database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.GetConnectionString()!;
            }

            await api.DisposeAsync();
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }

    private sealed class ActionRoundProbe(params TimeSpan?[] answers) : IFormActionRoundService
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
