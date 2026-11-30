using System.Net;
using System.Net.Http.Json;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;
public sealed partial class FormRuleEndpointsTests
{
    [Fact]
    public async Task Workflow_routes_require_record_read_and_controls_also_require_rule_management()
    {
        using var anonymous = factory.CreateClient();
        using var designer = await OperatorAsync([BusinessFormsPermissions.Read]);
        using var reader = await OperatorAsync([BusinessFormsPermissions.RecordsRead]);
        using var manager = await OperatorAsync([BusinessFormsPermissions.RulesManage]);
        using var both = await OperatorAsync([BusinessFormsPermissions.RecordsRead, BusinessFormsPermissions.RulesManage]);
        var recordId = Guid.NewGuid();
        var runId = Guid.NewGuid();
        var route = $"/api/forms/records/{recordId}/workflow";
        using var missingSession = await anonymous.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, missingSession.StatusCode);
        using var denied = await designer.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        using var missing = await reader.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        foreach (var action in new[] { "consult", "retry", "review" })
        {
            var control = $"/api/forms/records/{recordId}/actions/{runId}/{action}";
            using var unauthenticated = await anonymous.PostAsJsonAsync(control, new { recipientUserId = Guid.NewGuid(), expectedRevision = 0L, wasSent = false }, Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
            using var readOnly = await reader.PostAsJsonAsync(control, new { recipientUserId = Guid.NewGuid(), expectedRevision = 0L, wasSent = false }, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, readOnly.StatusCode);
            using var manageOnly = await manager.PostAsJsonAsync(control, new { recipientUserId = Guid.NewGuid(), expectedRevision = 0L, wasSent = false }, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, manageOnly.StatusCode);
            using var allowed = await both.PostAsJsonAsync(control, new { recipientUserId = Guid.NewGuid(), expectedRevision = 0L, wasSent = false }, Ct);
            Assert.Equal(HttpStatusCode.NotFound, allowed.StatusCode);
        }
        var recipientControl = $"/api/forms/records/{recordId}/actions/{runId}/recipients/{Guid.NewGuid()}/retry";
        using var recipientUnauthenticated = await anonymous.PostAsJsonAsync(recipientControl, new { expectedRevision = 0L }, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, recipientUnauthenticated.StatusCode);
        using var recipientReadOnly = await reader.PostAsJsonAsync(recipientControl, new { expectedRevision = 0L }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, recipientReadOnly.StatusCode);
        using var recipientManageOnly = await manager.PostAsJsonAsync(recipientControl, new { expectedRevision = 0L }, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, recipientManageOnly.StatusCode);
        using var recipientAllowed = await both.PostAsJsonAsync(recipientControl, new { expectedRevision = 0L }, Ct);
        Assert.Equal(HttpStatusCode.NotFound, recipientAllowed.StatusCode);
    }

    [Fact]
    public async Task Workflow_retries_only_the_selected_response_and_never_repeats_a_completed_run()
    {
        using var reader = await OperatorAsync([BusinessFormsPermissions.RecordsRead]);
        using var manager = await OperatorAsync([BusinessFormsPermissions.RecordsRead, BusinessFormsPermissions.RulesManage]);
        var seeded = await SeedWorkflowRunAsync(reader, FormActionRunState.Failed);
        var route = $"/api/forms/records/{seeded.RecordId}/workflow";
        using var readOnly = await reader.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.OK, readOnly.StatusCode);
        Assert.False((await readOnly.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("canRetry").GetBoolean());
        foreach (var culture in new[] { "es", "en" })
        {
            manager.DefaultRequestHeaders.AcceptLanguage.Clear(); manager.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
            using var view = await manager.GetAsync(route, Ct);
            Assert.Equal(HttpStatusCode.OK, view.StatusCode);
            Assert.True((await view.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("canRetry").GetBoolean());
            await FormWorkflowContractCapture.WriteAsync(view, "failed-" + culture, Ct);
        }
        using var mismatch = await manager.PostAsync($"/api/forms/records/{Guid.NewGuid()}/actions/{seeded.RunId}/retry", null, Ct);
        Assert.Equal(HttpStatusCode.NotFound, mismatch.StatusCode);
        using var retry = await manager.PostAsync($"/api/forms/records/{seeded.RecordId}/actions/{seeded.RunId}/retry", null, Ct);
        Assert.Equal(HttpStatusCode.Accepted, retry.StatusCode);
        Assert.Equal(route, retry.Headers.Location!.ToString());
        var retried = await retry.ReadJsonAsync();
        Assert.Equal("Waiting", retried.GetProperty("actions")[0].GetProperty("state").GetString());
        // F19: the detail says who asked, what and when.
        var asked = retried.GetProperty("actions")[0].GetProperty("lastRequest");
        Assert.Equal("Retry", asked.GetProperty("kind").GetString());
        Assert.NotEqual(Guid.Empty, asked.GetProperty("by").GetProperty("userId").GetGuid());
        Assert.True(asked.TryGetProperty("atUtc", out _));
        await FormWorkflowContractCapture.WriteAsync(retry, "retry-en", Ct);
        var completed = await SeedWorkflowRunAsync(reader, FormActionRunState.Completed);
        using var repeat = await manager.PostAsync($"/api/forms/records/{completed.RecordId}/actions/{completed.RunId}/retry", null, Ct);
        Assert.Equal(HttpStatusCode.Accepted, repeat.StatusCode);
        Assert.Equal("Completed", (await repeat.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("state").GetString());
        await FormWorkflowContractCapture.WriteAsync(repeat, "completed-en", Ct);
        await factory.ExecuteDbContextAsync(async db =>
        {
            var run = await db.Set<BusinessFormActionRun>().SingleAsync(run => run.Id == completed.RunId, Ct);
            Assert.Equal(1, run.Fence);
            Assert.Equal(1, await db.Set<BusinessFormActionRun>().CountAsync(run => run.RecordId == completed.RecordId, Ct));
            Assert.False(run.RetryRequested);
        });
    }

    [Fact]
    public async Task Consulting_an_uncertain_run_preserves_read_access_when_control_permission_is_revoked()
    {
        using var manager = await OperatorAsync([BusinessFormsPermissions.RecordsRead, BusinessFormsPermissions.RulesManage]);
        // N1: whoever gives or takes away a permission holds it; N2: the edit carries the revision it read.
        using var administrator = await OperatorAsync([Permissions.Roles.Manage, BusinessFormsPermissions.RecordsRead, BusinessFormsPermissions.RulesManage]);
        var seeded = await SeedWorkflowRunAsync(manager, FormActionRunState.Uncertain);
        var route = $"/api/forms/records/{seeded.RecordId}/workflow";
        var control = $"/api/forms/records/{seeded.RecordId}/actions/{seeded.RunId}/consult";
        using var uncertain = await manager.GetAsync(route, Ct);
        Assert.True((await uncertain.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("canConsult").GetBoolean());
        await FormWorkflowContractCapture.WriteAsync(uncertain, "uncertain-es", Ct);
        using var consultation = await manager.PostAsync(control, null, Ct);
        Assert.Equal(HttpStatusCode.Accepted, consultation.StatusCode);
        await FormWorkflowContractCapture.WriteAsync(consultation, "consult-es", Ct);
        var actor = Guid.Parse(manager.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var role = await factory.ExecuteDbContextAsync(db => db.UserRoles.Where(link => link.UserId == actor)
            .Join(db.Roles, link => link.RoleId, item => item.Id, (link, item) => new { item.Id, item.Name, item.Revision }).SingleAsync(Ct));
        using var revokeControl = await administrator.PutAsJsonAsync("/api/roles/" + role.Id,
            new { name = role.Name, description = (string?)null, permissions = new[] { BusinessFormsPermissions.RecordsRead }, expectedRevision = role.Revision }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, revokeControl.StatusCode);
        using var deniedControl = await manager.PostAsync(control, null, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedControl.StatusCode);
        await FormWorkflowContractCapture.WriteAsync(deniedControl, "control-forbidden-es", Ct);
        using var stillReadable = await manager.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.OK, stillReadable.StatusCode);
        Assert.False((await stillReadable.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("canConsult").GetBoolean());
        using var revokeRead = await administrator.PutAsJsonAsync("/api/roles/" + role.Id,
            new { name = role.Name, description = (string?)null, permissions = Array.Empty<string>(), expectedRevision = role.Revision + 1 }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, revokeRead.StatusCode);
        using var deniedRead = await manager.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.Forbidden, deniedRead.StatusCode);
        await FormWorkflowContractCapture.WriteAsync(deniedRead, "read-forbidden-es", Ct);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Workflow_review_records_human_evidence_and_never_offers_retry_before_a_confirmed_failure(bool wasSent)
    {
        using var manager=await OperatorAsync([BusinessFormsPermissions.RecordsRead,BusinessFormsPermissions.RulesManage]);
        var seeded=await SeedWorkflowRunAsync(manager,FormActionRunState.Uncertain);
        var root=$"/api/forms/records/{seeded.RecordId}";var action=$"{root}/actions/{seeded.RunId}";
        using var before=await manager.GetAsync(root+"/workflow",Ct);var item=(await before.ReadJsonAsync()).GetProperty("actions")[0];
        var expectedRevision=item.GetProperty("revision").GetInt64();var recipientUserId=item.GetProperty("recipients")[0].GetProperty("user").GetProperty("userId").GetGuid();
        Assert.True(item.GetProperty("recipients")[0].GetProperty("canReview").GetBoolean());Assert.False(item.GetProperty("canRetry").GetBoolean());
        using var retry=await manager.PostAsync(action+"/retry",null,Ct);Assert.Equal(HttpStatusCode.Conflict,retry.StatusCode);
        using var missingDecision=await manager.PostAsJsonAsync(action+"/review",new{recipientUserId,expectedRevision},Ct);Assert.Equal(HttpStatusCode.BadRequest,missingDecision.StatusCode);
        using var missingRevision=await manager.PostAsJsonAsync(action+"/review",new{recipientUserId,wasSent},Ct);Assert.Equal(HttpStatusCode.BadRequest,missingRevision.StatusCode);
        using var missingRecipient=await manager.PostAsJsonAsync(action+"/review",new{expectedRevision,wasSent},Ct);Assert.Equal(HttpStatusCode.BadRequest,missingRecipient.StatusCode);
        using var extraIdentity=await manager.PostAsJsonAsync(action+"/review",new{recipientUserId,expectedRevision,wasSent,reviewedBy=Guid.NewGuid()},Ct);Assert.Equal(HttpStatusCode.BadRequest,extraIdentity.StatusCode);
        using var wrongRecord=await manager.PostAsJsonAsync($"/api/forms/records/{Guid.NewGuid()}/actions/{seeded.RunId}/review",new{recipientUserId,expectedRevision,wasSent},Ct);Assert.Equal(HttpStatusCode.NotFound,wrongRecord.StatusCode);
        using var reviewed=await manager.PostAsJsonAsync(action+"/review",new{recipientUserId,expectedRevision,wasSent},Ct);Assert.Equal(HttpStatusCode.Accepted,reviewed.StatusCode);
        Assert.Equal(root+"/workflow",reviewed.Headers.Location!.ToString());
        var evidence=(await reviewed.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("recipients")[0].GetProperty("review");
        Assert.Equal(wasSent,evidence.GetProperty("wasSent").GetBoolean());
        Assert.Equal(manager.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single(),evidence.GetProperty("reviewedBy").GetProperty("userId").GetString());
        await FormWorkflowContractCapture.WriteAsync(reviewed,wasSent?"review-sent-es":"review-not-sent-es",Ct);
        await factory.ExecuteDbContextAsync(async db=>
        {
            var run=await db.Set<BusinessFormActionRun>().AsNoTracking().SingleAsync(run=>run.Id==seeded.RunId,Ct);
            Assert.True(run.DeliveryReviewRequested);Assert.Equal(wasSent,run.DeliveryReviewWasSent);Assert.False(run.RetryRequested);
            Assert.NotNull(run.DeliveryReviewedAtUtc);Assert.NotNull(run.DeliveryReviewedByUserId);
        });
        using var bypass=await manager.PostAsync(action+"/retry",null,Ct);Assert.Equal(HttpStatusCode.Conflict,bypass.StatusCode);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_worker_resolves_the_queued_review_without_sending_and_keeps_evidence_after_completion(bool wasSent)
    {
        using var manager=await OperatorAsync([BusinessFormsPermissions.RecordsRead,BusinessFormsPermissions.RulesManage]);
        var actor=Guid.Parse(manager.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var seeded=await SeedWorkflowRunAsync(manager,FormActionRunState.Uncertain);var channel=new CapturingFormActionChannel();
        channel.SetState(seeded.RunId,actor,new(StructuredRecordActionState.Uncertain));
        await using var workerHost=factory.WithWebHostBuilder(builder=>builder.ConfigureTestServices(services=>
        {
            services.RemoveAll<IStructuredRecordActionChannel>();services.AddSingleton<IStructuredRecordActionChannel>(channel);
        }));
        var root=$"/api/forms/records/{seeded.RecordId}";var recipientUserId=actor;
        using var pending=await manager.GetAsync(root+"/workflow",Ct);var expectedRevision=(await pending.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("revision").GetInt64();
        using var review=await manager.PostAsJsonAsync($"{root}/actions/{seeded.RunId}/review",new{recipientUserId,expectedRevision,wasSent},Ct);Assert.Equal(HttpStatusCode.Accepted,review.StatusCode);
        await workerHost.Services.GetRequiredService<FormActionBackgroundService>().ProcessNextAsync(seeded.RunId,Ct);
        Assert.Empty(channel.Messages);Assert.Equal(actor,Assert.Single(channel.Reviews).ReviewedByUserId);
        using var response=await manager.GetAsync(root+"/workflow",Ct);var action=(await response.ReadJsonAsync()).GetProperty("actions")[0];
        Assert.Equal(wasSent?"Completed":"Failed",action.GetProperty("state").GetString());Assert.Equal(!wasSent,action.GetProperty("canRetry").GetBoolean());
        Assert.False(action.GetProperty("recipients")[0].GetProperty("canReview").GetBoolean());Assert.Equal(wasSent,action.GetProperty("recipients")[0].GetProperty("review").GetProperty("wasSent").GetBoolean());
        using var replay=await manager.PostAsJsonAsync($"{root}/actions/{seeded.RunId}/review",new{recipientUserId,expectedRevision,wasSent},Ct);
        Assert.Equal(HttpStatusCode.Accepted,replay.StatusCode);
        var repeated=(await replay.ReadJsonAsync()).GetProperty("actions")[0];Assert.Equal(action.GetProperty("recipients")[0].GetProperty("review").GetRawText(),repeated.GetProperty("recipients")[0].GetProperty("review").GetRawText());
        Assert.Equal(action.GetProperty("revision").GetInt64(),repeated.GetProperty("revision").GetInt64());
        using var stale=await manager.PostAsJsonAsync($"{root}/actions/{seeded.RunId}/review",new{recipientUserId,expectedRevision,wasSent=!wasSent},Ct);Assert.Equal(HttpStatusCode.Conflict,stale.StatusCode);
        await FormWorkflowContractCapture.WriteAsync(response,wasSent?"review-completed-es":"review-failed-es",Ct);
        await factory.ExecuteDbContextAsync(async db=>
        {
            var run=await db.Set<BusinessFormActionRun>().AsNoTracking().SingleAsync(run=>run.Id==seeded.RunId,Ct);
            Assert.False(run.DeliveryReviewRequested);Assert.Equal(wasSent,run.DeliveryReviewWasSent);Assert.Equal(actor,run.DeliveryReviewedByUserId);
        });
    }
    [Fact]
    public async Task Workflow_describes_waiting_running_and_not_applicable_without_exposing_action_templates()
    {
        using var reader = await OperatorAsync([BusinessFormsPermissions.RecordsRead]);
        foreach (var state in new[] { FormActionRunState.Waiting, FormActionRunState.Running, FormActionRunState.NotApplicable })
        {
            var seeded = await SeedWorkflowRunAsync(reader, state);
            using var response = await reader.GetAsync($"/api/forms/records/{seeded.RecordId}/workflow", Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var action = (await response.ReadJsonAsync()).GetProperty("actions")[0];
            Assert.Equal(state.ToString(), action.GetProperty("state").GetString());
            Assert.False(action.GetProperty("canRetry").GetBoolean());
            Assert.False(action.GetProperty("canConsult").GetBoolean());
            Assert.DoesNotContain("Recibimos", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
            var name = state == FormActionRunState.NotApplicable ? "not-applicable" : state.ToString().ToLowerInvariant();
            await FormWorkflowContractCapture.WriteAsync(response, name + "-es", Ct);
        }
    }

    [Fact]
    public async Task Role_notifications_show_each_recipient_and_resolve_uncertainty_one_person_at_a_time()
    {
        using var manager=await OperatorAsync([BusinessFormsPermissions.RecordsRead,BusinessFormsPermissions.RulesManage]);
        using var employee=await OperatorAsync([BusinessFormsPermissions.RecordsRead]);
        var first=Guid.Parse(manager.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var second=Guid.Parse(employee.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var seeded=await SeedWorkflowRunAsync(manager,FormActionRunState.Uncertain,"NotifyRole",[first,second]);
        var channel=new CapturingFormActionChannel();channel.SetState(seeded.RunId,first,new(StructuredRecordActionState.Uncertain));channel.SetState(seeded.RunId,second,new(StructuredRecordActionState.Uncertain));
        await using var workerHost=factory.WithWebHostBuilder(builder=>builder.ConfigureTestServices(services=>
        {services.RemoveAll<IStructuredRecordActionChannel>();services.AddSingleton<IStructuredRecordActionChannel>(channel);}));
        var route=$"/api/forms/records/{seeded.RecordId}/workflow";var reviewRoute=$"/api/forms/records/{seeded.RecordId}/actions/{seeded.RunId}/review";
        using var initial=await manager.GetAsync(route,Ct);var initialAction=(await initial.ReadJsonAsync()).GetProperty("actions")[0];
        Assert.Equal(2,initialAction.GetProperty("recipients").GetArrayLength());
        Assert.DoesNotContain("Recibimos",await initial.Content.ReadAsStringAsync(Ct),StringComparison.Ordinal);
        await FormWorkflowContractCapture.WriteAsync(initial,"role-uncertain-es",Ct);
        using var outsider=await manager.PostAsJsonAsync(reviewRoute,new{recipientUserId=Guid.NewGuid(),expectedRevision=initialAction.GetProperty("revision").GetInt64(),wasSent=true},Ct);
        Assert.Equal(HttpStatusCode.Conflict,outsider.StatusCode);
        foreach(var target in new[]{(User:first,WasSent:true),(User:second,WasSent:false)})
        {
            using var current=await manager.GetAsync(route,Ct);var expectedRevision=(await current.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("revision").GetInt64();
            using var review=await manager.PostAsJsonAsync(reviewRoute,new{recipientUserId=target.User,expectedRevision,wasSent=target.WasSent},Ct);Assert.Equal(HttpStatusCode.Accepted,review.StatusCode);
            await workerHost.Services.GetRequiredService<FormActionBackgroundService>().ProcessNextAsync(seeded.RunId,Ct);
        }
        Assert.Empty(channel.Messages);Assert.Equal(2,channel.Reviews.Count);
        using var firstReplay=await manager.PostAsJsonAsync(reviewRoute,new{recipientUserId=first,expectedRevision=initialAction.GetProperty("revision").GetInt64(),wasSent=true},Ct);Assert.Equal(HttpStatusCode.Accepted,firstReplay.StatusCode);
        foreach(var culture in new[]{"es","en"})
        {
            manager.DefaultRequestHeaders.AcceptLanguage.Clear();manager.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
            using var completed=await manager.GetAsync(route,Ct);var action=(await completed.ReadJsonAsync()).GetProperty("actions")[0];
            Assert.Equal("Completed",action.GetProperty("state").GetString());Assert.False(action.GetProperty("canRetry").GetBoolean());
            var recipients=action.GetProperty("recipients").EnumerateArray().ToArray();
            Assert.Equal("Accepted",recipients.Single(item=>item.GetProperty("user").GetProperty("userId").GetGuid()==first).GetProperty("state").GetString());
            var notSent=recipients.Single(item=>item.GetProperty("user").GetProperty("userId").GetGuid()==second);
            Assert.Equal("Failed",notSent.GetProperty("state").GetString());Assert.True(notSent.GetProperty("canRetry").GetBoolean());
            Assert.All(recipients,item=>{Assert.Equal(System.Text.Json.JsonValueKind.Null,item.GetProperty("deliveredAtUtc").ValueKind);Assert.Equal(System.Text.Json.JsonValueKind.Null,item.GetProperty("readAtUtc").ValueKind);});
            await FormWorkflowContractCapture.WriteAsync(completed,"role-completed-"+culture,Ct);
        }
    }

    [Fact]
    public async Task A_person_of_a_completed_role_notice_is_retried_alone_with_the_current_revision()
    {
        using var manager=await OperatorAsync([BusinessFormsPermissions.RecordsRead,BusinessFormsPermissions.RulesManage]);
        using var employee=await OperatorAsync([BusinessFormsPermissions.RecordsRead]);
        var first=Guid.Parse(manager.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var second=Guid.Parse(employee.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var seeded=await SeedWorkflowRunAsync(manager,FormActionRunState.Completed,"NotifyRole",[first,second],
            new Dictionary<Guid,StructuredRecordActionResponse>{[second]=new(StructuredRecordActionState.Failed,"WhatsApp.FormAction.RecipientUnavailable",true)});
        var channel=new CapturingFormActionChannel();channel.SetState(seeded.RunId,first,new(StructuredRecordActionState.Accepted));
        await using var workerHost=factory.WithWebHostBuilder(builder=>builder.ConfigureTestServices(services=>
        {services.RemoveAll<IStructuredRecordActionChannel>();services.AddSingleton<IStructuredRecordActionChannel>(channel);}));
        var route=$"/api/forms/records/{seeded.RecordId}/workflow";var control=$"/api/forms/records/{seeded.RecordId}/actions/{seeded.RunId}/recipients/";
        long revision=0;
        foreach(var culture in new[]{"es","en"})
        {
            manager.DefaultRequestHeaders.AcceptLanguage.Clear();manager.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
            using var offered=await manager.GetAsync(route,Ct);var action=(await offered.ReadJsonAsync()).GetProperty("actions")[0];revision=action.GetProperty("revision").GetInt64();
            Assert.Equal("Completed",action.GetProperty("state").GetString());Assert.False(action.GetProperty("canRetry").GetBoolean());
            var recipients=action.GetProperty("recipients").EnumerateArray().ToArray();
            Assert.False(recipients.Single(item=>item.GetProperty("user").GetProperty("userId").GetGuid()==first).GetProperty("canRetry").GetBoolean());
            Assert.True(recipients.Single(item=>item.GetProperty("user").GetProperty("userId").GetGuid()==second).GetProperty("canRetry").GetBoolean());
            await FormWorkflowContractCapture.WriteAsync(offered,"role-retry-offered-"+culture,Ct);
        }
        using var readOnly=await employee.GetAsync(route,Ct);
        Assert.All((await readOnly.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("recipients").EnumerateArray(),item=>Assert.False(item.GetProperty("canRetry").GetBoolean()));
        using var missingRevision=await manager.PostAsJsonAsync(control+second+"/retry",new{},Ct);Assert.Equal(HttpStatusCode.BadRequest,missingRevision.StatusCode);
        using var extraRecipient=await manager.PostAsJsonAsync(control+second+"/retry",new{expectedRevision=revision,recipientUserId=second},Ct);Assert.Equal(HttpStatusCode.BadRequest,extraRecipient.StatusCode);
        using var accepted=await manager.PostAsJsonAsync(control+first+"/retry",new{expectedRevision=revision},Ct);Assert.Equal(HttpStatusCode.Conflict,accepted.StatusCode);
        using var stale=await manager.PostAsJsonAsync(control+second+"/retry",new{expectedRevision=revision+1},Ct);Assert.Equal(HttpStatusCode.Conflict,stale.StatusCode);
        using var wrongRecord=await manager.PostAsJsonAsync($"/api/forms/records/{Guid.NewGuid()}/actions/{seeded.RunId}/recipients/{second}/retry",new{expectedRevision=revision},Ct);
        Assert.Equal(HttpStatusCode.NotFound,wrongRecord.StatusCode);
        using var retried=await manager.PostAsJsonAsync(control+second+"/retry",new{expectedRevision=revision},Ct);Assert.Equal(HttpStatusCode.Accepted,retried.StatusCode);
        Assert.Equal(route,retried.Headers.Location!.ToString());
        Assert.Equal("Waiting",(await retried.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("state").GetString());
        await FormWorkflowContractCapture.WriteAsync(retried,"role-retry-en",Ct);
        using var replay=await manager.PostAsJsonAsync(control+second+"/retry",new{expectedRevision=revision},Ct);Assert.Equal(HttpStatusCode.Accepted,replay.StatusCode);
        await workerHost.Services.GetRequiredService<FormActionBackgroundService>().ProcessNextAsync(seeded.RunId,Ct);
        Assert.Equal(second,Assert.Single(channel.Messages).RecipientUserId);
        using var done=await manager.GetAsync(route,Ct);var finished=(await done.ReadJsonAsync()).GetProperty("actions")[0];
        Assert.Equal("Completed",finished.GetProperty("state").GetString());
        Assert.All(finished.GetProperty("recipients").EnumerateArray(),item=>{Assert.Equal("Accepted",item.GetProperty("state").GetString());Assert.False(item.GetProperty("canRetry").GetBoolean());});
        await FormWorkflowContractCapture.WriteAsync(done,"role-retried-en",Ct);
        using var again=await manager.PostAsJsonAsync(control+second+"/retry",new{expectedRevision=finished.GetProperty("revision").GetInt64()},Ct);
        Assert.Equal(HttpStatusCode.Conflict,again.StatusCode);
        await factory.ExecuteDbContextAsync(async db=>
        {
            var run=await db.Set<BusinessFormActionRun>().AsNoTracking().SingleAsync(run=>run.Id==seeded.RunId,Ct);
            Assert.Equal(FormActionRunState.Completed,run.State);Assert.False(run.RetryRequested);Assert.Null(run.RetryRecipientUserId);Assert.Equal(revision+1,run.Fence);
        });
    }

    [Fact]
    public async Task Completed_role_history_observes_real_receipt_metadata_without_reopening_the_run_or_rewriting_review()
    {
        using var manager = await OperatorAsync([BusinessFormsPermissions.RecordsRead, BusinessFormsPermissions.RulesManage]);
        var actor = Guid.Parse(manager.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        var seeded = await SeedWorkflowRunAsync(manager, FormActionRunState.Uncertain, "NotifyRole", [actor]);
        var channel = new CapturingFormActionChannel();
        channel.SetState(seeded.RunId, actor, new(StructuredRecordActionState.Uncertain));
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IStructuredRecordActionChannel>();
            services.AddSingleton<IStructuredRecordActionChannel>(channel);
        }));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, actor.ToString());
        var route = $"/api/forms/records/{seeded.RecordId}/workflow";
        using var initial = await client.GetAsync(route, Ct);
        var revision = (await initial.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("revision").GetInt64();
        using var review = await client.PostAsJsonAsync($"/api/forms/records/{seeded.RecordId}/actions/{seeded.RunId}/review",
            new { recipientUserId = actor, expectedRevision = revision, wasSent = false }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, review.StatusCode);
        await host.Services.GetRequiredService<FormActionBackgroundService>().ProcessNextAsync(seeded.RunId, Ct);
        using var completed = await client.GetAsync(route, Ct);
        var savedAction = (await completed.ReadJsonAsync()).GetProperty("actions")[0];
        var savedReview = savedAction.GetProperty("recipients")[0].GetProperty("review");
        Assert.False(savedReview.GetProperty("wasSent").GetBoolean());
        var saved = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormActionRun>().AsNoTracking()
            .Where(run => run.Id == seeded.RunId).Select(run => new { run.State, run.Fence, run.OutcomeJson, run.UpdatedAtUtc }).SingleAsync(Ct));
        var readAt = factory.Clock.GetUtcNow().UtcDateTime;
        foreach (var deliveredAt in new DateTime?[] { null, readAt.AddMinutes(-1) })
        {
            channel.SetState(seeded.RunId, actor, new(StructuredRecordActionState.Accepted, Receipt: new(deliveredAt, readAt)));
            foreach (var culture in new[] { "es", "en" })
            {
                client.DefaultRequestHeaders.AcceptLanguage.Clear();
                client.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
                using var response = await client.GetAsync(route, Ct);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var action = (await response.ReadJsonAsync()).GetProperty("actions")[0];
                var recipient = action.GetProperty("recipients")[0];
                Assert.Equal("Completed", action.GetProperty("state").GetString());
                Assert.Equal(saved.Fence, action.GetProperty("revision").GetInt64());
                Assert.False(action.GetProperty("canRetry").GetBoolean());
                Assert.False(recipient.GetProperty("canReview").GetBoolean());
                Assert.Equal("Accepted", recipient.GetProperty("state").GetString());
                Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(
                    System.Text.Json.Nodes.JsonNode.Parse(savedReview.GetRawText()),
                    System.Text.Json.Nodes.JsonNode.Parse(recipient.GetProperty("review").GetRawText())));
                Assert.Equal(readAt, recipient.GetProperty("readAtUtc").GetDateTime());
                if (deliveredAt is { } date) Assert.Equal(date, recipient.GetProperty("deliveredAtUtc").GetDateTime());
                else Assert.Equal(System.Text.Json.JsonValueKind.Null, recipient.GetProperty("deliveredAtUtc").ValueKind);
                await FormWorkflowContractCapture.WriteAsync(response,
                    (deliveredAt is null ? "role-late-accepted-read-only-" : "role-delivered-read-") + culture, Ct);
            }
        }
        var after = await factory.ExecuteDbContextAsync(db => db.Set<BusinessFormActionRun>().AsNoTracking()
            .Where(run => run.Id == seeded.RunId).Select(run => new { run.State, run.Fence, run.OutcomeJson, run.UpdatedAtUtc }).SingleAsync(Ct));
        Assert.Equal(saved, after);
        Assert.Empty(channel.Messages);
        Assert.Single(channel.Reviews);
    }

    // VF2-A: a notice to a role names the role it sealed, with its current name, so the activity says «Rol Supervisor»; a role that no
    // longer exists, a notice sealed before the run kept its role and any other action come without it.
    [Fact]
    public async Task A_role_notice_names_its_role_with_its_current_name_and_other_actions_omit_it()
    {
        using var reader = await OperatorAsync([BusinessFormsPermissions.RecordsRead]);
        var name = "Supervisor " + Guid.NewGuid().ToString("N")[..8];
        var roleId = await factory.ExecuteDbContextAsync(async db =>
        {
            var role = new ArquitecturaBase.Infrastructure.Identity.ApplicationRole(name) { NormalizedName = name.ToUpperInvariant() };
            db.Roles.Add(role);
            await db.SaveChangesAsync(Ct);
            return role.Id;
        });
        var seeded = await SeedWorkflowRunAsync(reader, FormActionRunState.Completed, "NotifyRole", noticeRoleId: roleId);
        var route = $"/api/forms/records/{seeded.RecordId}/workflow";
        foreach (var culture in new[] { "es", "en" })
        {
            reader.DefaultRequestHeaders.AcceptLanguage.Clear(); reader.DefaultRequestHeaders.AcceptLanguage.ParseAdd(culture);
            using var response = await reader.GetAsync(route, Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(name, (await response.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("roleName").GetString());
            await FormWorkflowContractCapture.WriteAsync(response, "role-name-" + culture, Ct);
        }
        var renamed = "Ingeniero " + Guid.NewGuid().ToString("N")[..8];
        await factory.ExecuteDbContextAsync(async db =>
        {
            var role = await db.Roles.SingleAsync(item => item.Id == roleId, Ct);
            role.Name = renamed; role.NormalizedName = renamed.ToUpperInvariant();
            await db.SaveChangesAsync(Ct);
        });
        using var current = await reader.GetAsync(route, Ct);
        Assert.Equal(renamed, (await current.ReadJsonAsync()).GetProperty("actions")[0].GetProperty("roleName").GetString());
        await factory.ExecuteDbContextAsync(async db =>
        {
            db.Roles.Remove(await db.Roles.SingleAsync(item => item.Id == roleId, Ct));
            await db.SaveChangesAsync(Ct);
        });
        var older = await SeedWorkflowRunAsync(reader, FormActionRunState.Completed, "NotifyRole");
        var author = await SeedWorkflowRunAsync(reader, FormActionRunState.Completed);
        foreach (var recordId in new[] { seeded.RecordId, older.RecordId, author.RecordId })
        {
            using var response = await reader.GetAsync($"/api/forms/records/{recordId}/workflow", Ct);
            Assert.False((await response.ReadJsonAsync()).GetProperty("actions")[0].TryGetProperty("roleName", out _));
        }
        var schema = (await OpenApiTests.ReadDocumentAsync(factory)).GetProperty("components").GetProperty("schemas").GetProperty("FormActionRunResponse");
        Assert.Contains("string", schema.GetProperty("properties").GetProperty("roleName").GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("roleName", schema.TryGetProperty("required", out var required) ? required.EnumerateArray().Select(value => value.GetString()).ToArray() : []);
    }

    private async Task<(Guid RecordId, Guid RunId)> SeedWorkflowRunAsync(HttpClient actorClient, FormActionRunState state,string kind="NotifyAuthor",IReadOnlyList<Guid>? recipients=null,
        IReadOnlyDictionary<Guid,StructuredRecordActionResponse>? statuses=null,Guid? noticeRoleId=null)
    {
        var sheet = await SeedSheetAsync(actorClient, 0);
        var actor = Guid.Parse(actorClient.DefaultRequestHeaders.GetValues(TestAuthHandler.UserIdHeader).Single());
        return await factory.ExecuteDbContextAsync(async db =>
        {
            var definition = await db.Set<BusinessFormDefinition>().SingleAsync(item => item.Id == sheet.Id, Ct);
            var version = await db.Set<BusinessFormVersion>().SingleAsync(item => item.Id == definition.ActiveVersionId, Ct);
            var action = new FormRuleAction(Guid.NewGuid(), kind, kind is "NotifyRole" or "RequestApproval" ? noticeRoleId ?? Guid.NewGuid() : null,
                kind == "RequestApproval" ? null : new Dictionary<string, string> { ["es"] = "Recibimos {número}" }, false);
            var rule = new FormRule(Guid.NewGuid(), "Received", [], [action]);
            var ruleSet = BusinessFormRuleSet.Create(definition.Id, 1, "es", FormDraftPolicy.Serialize(new[] { rule }), kind == "RequestApproval", version.SchemaJson);
            db.Set<BusinessFormRuleSet>().Add(ruleSet);
            await db.SaveChangesAsync(Ct);
            definition.SetActiveRuleSetId(ruleSet.Id);
            var now = new DateTime(2026, 10, 16, 12, 0, 0, DateTimeKind.Utc);
            var record = BusinessFormRecord.Create(definition.Id, version.Id, definition.AllocateRecordNumber(), actor, Guid.NewGuid(), now, "[]", ruleSet.Id);
            db.Set<BusinessFormRecord>().Add(record);
            db.Set<BusinessFormCaptureReceipt>().Add(BusinessFormCaptureReceipt.Complete(record.SourceReceiptId, definition.Id, version.Id, "test-workflow", record.Id, record.Number, now));
            var config = new FormActionSnapshot(kind == "RequestApproval" ? action.RoleId : null, null, null,
                kind == "RequestApproval" ? [] : (recipients ?? [actor]).Select(id => new FormActionRecipient(id, "es", "Recibimos la respuesta", "Employee " + id)).ToArray(), null,
                NoticeRoleId: noticeRoleId);
            var run = BusinessFormActionRun.Create(definition.Id, record.Id, ruleSet.Id, rule.Id, action.Id, "Received", kind, 0, null,
                FormDraftPolicy.Serialize(config), state != FormActionRunState.NotApplicable, now);
            if (state is not (FormActionRunState.Waiting or FormActionRunState.NotApplicable))
            {
                var reservation = run.Reserve(now, TimeSpan.FromMinutes(2));
                Assert.True(reservation.IsSuccess);
                Assert.True(run.RecordOutcome(reservation.Value.Fence, now, state, state == FormActionRunState.Completed ? null : FormActionErrors.EffectUnconfirmed.Code,
                    state == FormActionRunState.Failed,FormDraftPolicy.Serialize(new FormActionOutcomeResponse(state,Recipients:(recipients??[actor]).Select(id=>new FormActionRecipientOutcome(id,"Employee "+id,"phone",statuses?.GetValueOrDefault(id)??new(state==FormActionRunState.Uncertain?StructuredRecordActionState.Uncertain:state==FormActionRunState.Completed?StructuredRecordActionState.Accepted:StructuredRecordActionState.Failed))).ToArray()))).IsSuccess);
            }
            db.Set<BusinessFormActionRun>().Add(run);
            await db.SaveChangesAsync(Ct);
            return (record.Id, run.Id);
        });
    }
}
