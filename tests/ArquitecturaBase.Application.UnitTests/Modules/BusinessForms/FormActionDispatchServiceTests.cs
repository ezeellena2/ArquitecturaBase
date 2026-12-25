using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.Models.Emails;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

public sealed class FormActionDispatchServiceTests
{
    [Fact]
    public async Task A_failed_predecessor_blocks_only_its_own_rule()
    {
        var fixture = new FormActionFixture();
        var chained = new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action(), FormActionFixture.Action()]);
        var independent = new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action()]);
        var (record, snapshot) = fixture.Capture([chained, independent]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var service = Dispatch(fixture);
        var first = fixture.Runs.Runs.Single(run => run.RuleId == chained.Id && run.Order == 0);
        var second = fixture.Runs.Runs.Single(run => run.RuleId == chained.Id && run.Order == 1);
        var other = fixture.Runs.Runs.Single(run => run.RuleId == independent.Id);
        Assert.Null((await service.ReserveAsync(second.Id, CancellationToken.None)).Value);
        var work = (await service.ReserveAsync(first.Id, CancellationToken.None)).Value;
        Assert.NotNull(work);
        Assert.True((await service.CompleteAsync(work, new(FormActionRunState.Failed, FormActionErrors.EffectUnconfirmed.Code, true), CancellationToken.None)).IsSuccess);
        Assert.Null((await service.ReserveAsync(second.Id, CancellationToken.None)).Value);
        Assert.NotNull((await service.ReserveAsync(other.Id, CancellationToken.None)).Value);
        Assert.Equal(FormActionRunState.Waiting, second.State);
        Assert.Equal(0, second.Fence);
    }

    // F2: an effect left in doubt by a local error is asked about again on its own, with a growing wait, and a consult never sends again.
    [Fact]
    public async Task A_pdf_left_in_doubt_is_consulted_again_on_its_own_with_a_growing_wait_and_then_waits_for_a_person()
    {
        var fixture = new FormActionFixture();
        var (record, snapshot) = fixture.Capture([new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action("GeneratePdf")])]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var service = Dispatch(fixture);
        var run = Assert.Single(fixture.Runs.Runs);
        var first = (await service.ReserveAsync(run.Id, CancellationToken.None)).Value!;
        Assert.False(first.ReconciliationOnly);
        Assert.True((await service.CompleteAsync(first, new(FormActionRunState.Uncertain, FormActionErrors.EffectUnconfirmed.Code), CancellationToken.None)).IsSuccess);
        Assert.Equal(FormActionRunState.Running, run.State);
        Assert.Null((await service.ReserveAsync(run.Id, CancellationToken.None)).Value);
        fixture.Clock.Advance(BusinessFormActionRun.AutoConsultDelay(0));
        var consult = (await service.ReserveAsync(run.Id, CancellationToken.None)).Value!;
        Assert.True(consult.ReconciliationOnly);
        Assert.True((await service.CompleteAsync(consult, new(FormActionRunState.Uncertain, FormActionErrors.EffectUnconfirmed.Code), CancellationToken.None)).IsSuccess);
        fixture.Clock.Advance(BusinessFormActionRun.AutoConsultDelay(0));
        Assert.Null((await service.ReserveAsync(run.Id, CancellationToken.None)).Value);
        fixture.Clock.Advance(BusinessFormActionRun.AutoConsultDelay(1));
        for (var attempt = 2; attempt < BusinessFormActionRun.MaxAutoConsults; attempt++)
        {
            var work = (await service.ReserveAsync(run.Id, CancellationToken.None)).Value!;
            Assert.True((await service.CompleteAsync(work, new(FormActionRunState.Uncertain, FormActionErrors.EffectUnconfirmed.Code), CancellationToken.None)).IsSuccess);
            Assert.Equal(FormActionRunState.Running, run.State);
            fixture.Clock.Advance(BusinessFormActionRun.AutoConsultDelay(attempt));
        }
        var last = (await service.ReserveAsync(run.Id, CancellationToken.None)).Value!;
        Assert.True((await service.CompleteAsync(last, new(FormActionRunState.Uncertain, FormActionErrors.EffectUnconfirmed.Code), CancellationToken.None)).IsSuccess);
        Assert.Equal(FormActionRunState.Uncertain, run.State);
    }

    // F28: a kind this version does not know is left for the version that does, never reserved nor failed.
    [Fact]
    public async Task An_action_of_a_kind_this_version_does_not_know_keeps_waiting()
    {
        var fixture = new FormActionFixture();
        var (record, snapshot) = fixture.Capture([new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action()])]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var known = Assert.Single(fixture.Runs.Runs);
        var unknown = BusinessFormActionRun.Create(known.DefinitionId, known.RecordId, known.RuleSetId, Guid.NewGuid(), Guid.NewGuid(), "Received", "FutureKind", 0, null, known.SnapshotJson, true, fixture.Clock.GetUtcNow().UtcDateTime);
        fixture.Runs.Runs.Add(unknown);
        var service = Dispatch(fixture);
        Assert.Null((await service.ReserveAsync(unknown.Id, CancellationToken.None)).Value);
        Assert.Equal((FormActionRunState.Waiting, 0L), (unknown.State, unknown.Fence));
        Assert.NotNull((await service.ReserveAsync(known.Id, CancellationToken.None)).Value);
    }

    // F28: every kind of action the rule editor accepts (the ones the policy lets a rule keep) is one the worker reserves.
    public static TheoryData<string> EditorKinds() => [.. FormActionKinds.Known];

    [Theory]
    [MemberData(nameof(EditorKinds))]
    public async Task The_worker_reserves_every_kind_of_action_the_rule_editor_accepts(string kind)
    {
        var fixture = new FormActionFixture();
        var (record, snapshot) = fixture.Capture([new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action(kind) with { RoleId = fixture.Rules.RoleId, Text = new Dictionary<string, string> { ["es"] = "Hola" } }])]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var run = Assert.Single(fixture.Runs.Runs);
        Assert.Equal(kind, run.Kind);

        await Dispatch(fixture).ReserveAsync(run.Id, CancellationToken.None);

        // Taken by this version, whatever it then did with it: a kind it skips as unknown stays waiting with no fence.
        Assert.True(run.Fence > 0);
    }

    // Decision 4: a notice to a role goes to who is in it when it is sent; whoever left is skipped as «No aplica» and does not stop the rest.
    [Fact]
    public async Task A_role_notice_skips_as_not_applicable_who_left_the_role_since_the_capture()
    {
        var fixture = new FormActionFixture();
        var rule = new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action("NotifyRole") with { RoleId = fixture.Rules.RoleId }]);
        var stays = Guid.NewGuid(); var leaves = Guid.NewGuid();
        fixture.Recipients.People.Clear();
        fixture.Recipients.People[stays] = new(stays, "es", "Stays"); fixture.Recipients.People[leaves] = new(leaves, "es", "Leaves");
        var (record, snapshot) = fixture.Capture([rule]);
        fixture.Recipients.People[record.ActorUserId] = new(record.ActorUserId, "en", "Author");
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        fixture.Recipients.People.Remove(leaves);
        var run = Assert.Single(fixture.Runs.Runs);
        var work = (await Dispatch(fixture).ReserveAsync(run.Id, CancellationToken.None)).Value!;
        Assert.Equal(new[] { leaves }, work.NoLongerInRole);
        var channel = new FakeFormActionChannel();
        var effect = new FormActionEffectService(fixture.Pdf, [channel], NullLogger<FormActionEffectService>.Instance, new FormRecordResultReaderDouble());
        var outcome = await effect.ExecuteAsync(work, CancellationToken.None);
        Assert.Equal(FormActionRunState.Completed, outcome.State);
        var skipped = Assert.Single(outcome.Recipients!, item => item.UserId == leaves);
        Assert.Equal((StructuredRecordActionState.NotApplicable, FormActionErrors.NoLongerInRole.Code), (skipped.Status.State, skipped.Status.FailureCode));
        Assert.DoesNotContain(channel.Messages, message => message.RecipientUserId == leaves);
        Assert.Contains(channel.Messages, message => message.RecipientUserId == stays);
    }

    // B3: «Pedir aprobación» to a role without active members opens no task nobody can decide: it fails with its own reason and retries with someone in it.
    [Fact]
    public async Task Requesting_approval_from_a_role_without_members_fails_with_its_own_reason_and_retries_once_it_has_someone()
    {
        var fixture = new FormActionFixture();
        var rule = new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action("RequestApproval") with { RoleId = fixture.Rules.RoleId }]);
        var (record, snapshot) = fixture.Capture([rule]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        fixture.Recipients.People.Clear();
        var service = Dispatch(fixture);
        var run = Assert.Single(fixture.Runs.Runs);
        Assert.Null((await service.ReserveAsync(run.Id, CancellationToken.None)).Value);
        Assert.Equal((FormActionRunState.Failed, FormRuleErrors.RoleWithoutMembers.Code, true), (run.State, run.FailureCode, run.CanRetry));
        Assert.Empty(fixture.Runs.Tasks);
        Assert.Equal(FormRecordState.Received, record.State);
        var member = Guid.NewGuid();
        fixture.Recipients.People[member] = new(member, "es", "Member");
        Assert.True(run.RequestRetry(fixture.Clock.GetUtcNow().UtcDateTime).IsSuccess);
        Assert.Null((await service.ReserveAsync(run.Id, CancellationToken.None)).Value);
        Assert.Equal(FormActionRunState.Completed, run.State);
        Assert.Single(fixture.Runs.Tasks);
    }

    // B3: whoever loaded the response cannot decide it, so a role whose only member is its author has nobody who can decide either.
    [Fact]
    public async Task Requesting_approval_from_a_role_whose_only_member_loaded_the_response_fails_like_one_without_members()
    {
        var fixture = new FormActionFixture();
        var rule = new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action("RequestApproval") with { RoleId = fixture.Rules.RoleId }]);
        var (record, snapshot) = fixture.Capture([rule]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        Assert.Equal([record.ActorUserId], fixture.Recipients.People.Keys);
        var service = Dispatch(fixture);
        var run = Assert.Single(fixture.Runs.Runs);
        Assert.Null((await service.ReserveAsync(run.Id, CancellationToken.None)).Value);
        Assert.Equal((FormActionRunState.Failed, FormRuleErrors.RoleWithoutMembers.Code, true), (run.State, run.FailureCode, run.CanRetry));
        Assert.Empty(fixture.Runs.Tasks);
        var other = Guid.NewGuid();
        fixture.Recipients.People[other] = new(other, "es", "Other");
        Assert.True(run.RequestRetry(fixture.Clock.GetUtcNow().UtcDateTime).IsSuccess);
        Assert.Null((await service.ReserveAsync(run.Id, CancellationToken.None)).Value);
        Assert.Equal(FormActionRunState.Completed, run.State);
        Assert.Single(fixture.Runs.Tasks);
    }

    // AB-66: whoever corrected an earlier version, or passed it from a document, set its values as much as who corrected it last.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Requesting_approval_leaves_out_whoever_set_the_values_of_an_earlier_version(bool document)
    {
        var fixture = new FormActionFixture();
        var rule = new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action("RequestApproval") with { RoleId = fixture.Rules.RoleId }]);
        var (original, snapshot) = fixture.Capture([rule]);
        var earlier = Guid.NewGuid();
        var last = Guid.NewGuid();
        if (document) fixture.Runs.DocumentReviewers.Add(earlier);
        var first = original.Correct(original.VersionId, Guid.NewGuid(), original.ValuesJson, original.RuleSetId, null, document ? last : earlier, "Reason").Value;
        var current = first.Correct(original.VersionId, Guid.NewGuid(), original.ValuesJson, original.RuleSetId, null, last, "Reason").Value;
        fixture.Runs.Records.AddRange([first, current]);
        await fixture.Recorder.RecordAsync(current, snapshot, "Received", CancellationToken.None);
        fixture.Recipients.People.Clear();
        foreach (var member in new[] { original.ActorUserId, earlier, last }) fixture.Recipients.People[member] = new(member, "es", "Member");
        var run = Assert.Single(fixture.Runs.Runs);
        Assert.Null((await Dispatch(fixture).ReserveAsync(run.Id, CancellationToken.None)).Value);
        Assert.Equal((FormActionRunState.Failed, FormRuleErrors.RoleWithoutMembers.Code, true), (run.State, run.FailureCode, run.CanRetry));
        Assert.Empty(fixture.Runs.Tasks);
    }

    // RC4-A: with «Puede decidir quien cargó», whoever loaded the response can decide it, so it counts; the task carries both choices.
    [Fact]
    public async Task Requesting_approval_that_lets_its_author_decide_opens_the_task_when_the_only_member_loaded_the_response()
    {
        var fixture = new FormActionFixture();
        var rule = new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action("RequestApproval") with { RoleId = fixture.Rules.RoleId, AuthorMayDecide = true, ReasonOptional = true }]);
        var (record, snapshot) = fixture.Capture([rule]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        Assert.Equal([record.ActorUserId], fixture.Recipients.People.Keys);
        var run = Assert.Single(fixture.Runs.Runs);
        Assert.Null((await Dispatch(fixture).ReserveAsync(run.Id, CancellationToken.None)).Value);
        Assert.Equal(FormActionRunState.Completed, run.State);
        var task = Assert.Single(fixture.Runs.Tasks);
        Assert.True(task.AuthorMayDecide);
        Assert.True(task.ReasonOptional);
        Assert.Equal(FormRecordState.PendingApproval, record.State);
    }
    [Fact]
    public void A_run_sealed_before_the_choices_reads_today_rules_and_seals_them_only_when_they_change()
    {
        var stored = FormDraftPolicy.Read<FormActionSnapshot>($$"""{"approvalRoleId":"{{Guid.NewGuid()}}","pdf":null,"pdfRunId":null,"recipients":[],"preparationFailureCode":null}""");
        Assert.False(stored.ApprovalAuthorMayDecide);
        Assert.False(stored.ApprovalReasonOptional);
        Assert.DoesNotContain("approvalAuthorMayDecide", FormDraftPolicy.Serialize(stored), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("approvalReasonOptional", FormDraftPolicy.Serialize(stored), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("approvalAuthorMayDecide", FormDraftPolicy.Serialize(stored with { ApprovalAuthorMayDecide = true }), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task What_needs_a_decision_is_not_consulted_on_its_own()
    {
        var fixture = new FormActionFixture();
        var (record, snapshot) = fixture.Capture([new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action()])]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var service = Dispatch(fixture);
        var run = Assert.Single(fixture.Runs.Runs);
        var work = (await service.ReserveAsync(run.Id, CancellationToken.None)).Value!;
        Assert.True((await service.CompleteAsync(work, new(FormActionRunState.Uncertain, "WhatsApp.Send.Unconfirmed"), CancellationToken.None)).IsSuccess);
        Assert.Equal(FormActionRunState.Uncertain, run.State);
        fixture.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Null((await service.ReserveAsync(run.Id, CancellationToken.None)).Value);
    }

    [Fact]
    public async Task Requesting_approval_confirms_task_response_and_run_in_one_transaction()
    {
        var fixture = new FormActionFixture();
        var rule = new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action("RequestApproval") with { RoleId = fixture.Rules.RoleId }]);
        var (record, snapshot) = fixture.Capture([rule]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var approver = Guid.NewGuid();
        fixture.Recipients.People[approver] = new(approver, "es", "Approver");
        var run = Assert.Single(fixture.Runs.Runs);
        var boundary = new FakeUnitOfWork { OnCommit = () =>
        {
            var task = Assert.Single(fixture.Runs.Tasks);
            Assert.Equal(record.ActorUserId, task.AuthorUserId);
            Assert.Equal(record.RuleSetId, task.RuleSetId);
            Assert.Equal(fixture.Rules.RoleId, task.RoleId);
            Assert.Equal(FormRecordState.PendingApproval, record.State);
            Assert.Equal(FormActionRunState.Completed, run.State);
        }};
        var service = Dispatch(fixture, boundary);
        Assert.Null((await service.ReserveAsync(run.Id, CancellationToken.None)).Value);
        Assert.Equal(1, boundary.Transactions);
        Assert.Equal(1, boundary.Commits);
        Assert.False(boundary.InTransaction);
        Assert.Equal(0, fixture.Pdf.Prepared);
        Assert.Empty(fixture.Pdf.Executed);
    }

    [Fact]
    public async Task Another_matching_approval_rule_fails_without_opening_a_second_task()
    {
        var fixture = new FormActionFixture();
        var rules = Enumerable.Range(0, 2).Select(_ => new FormRule(Guid.NewGuid(), "Received", [],
            [FormActionFixture.Action("RequestApproval") with { RoleId = fixture.Rules.RoleId }])).ToArray();
        var (record, snapshot) = fixture.Capture(rules);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var approver = Guid.NewGuid();
        fixture.Recipients.People[approver] = new(approver, "es", "Approver");
        var service = Dispatch(fixture);
        foreach (var run in fixture.Runs.Runs) Assert.Null((await service.ReserveAsync(run.Id, CancellationToken.None)).Value);
        Assert.Single(fixture.Runs.Tasks);
        Assert.Equal(FormRecordState.PendingApproval, record.State);
        var failed = Assert.Single(fixture.Runs.Runs, run => run.State == FormActionRunState.Failed);
        Assert.Equal(FormActionErrors.ApprovalAlreadyPending.Code, failed.FailureCode);
        Assert.False(failed.CanRetry);
    }

    [Fact]
    public async Task A_stale_pdf_reservation_cannot_confirm_metadata_or_repeat_a_confirmed_copy()
    {
        var fixture = new FormActionFixture();
        var rule = new FormRule(Guid.NewGuid(), "Approved", [], [FormActionFixture.Action("GeneratePdf")]);
        var (record, snapshot) = fixture.Capture([rule]);
        snapshot = snapshot with { Decision = new(Guid.NewGuid(), Guid.NewGuid(), "Supervisor", fixture.Clock.GetUtcNow().UtcDateTime, "Approved", null) };
        await fixture.Recorder.RecordAsync(record, snapshot, "Approved", CancellationToken.None);
        var documents = new MemoryFormDocumentRepository();
        var files = new MemoryStoredFileRepository();
        var service = Dispatch(fixture, documents: documents, files: files);
        var run = Assert.Single(fixture.Runs.Runs);
        var late = (await service.ReserveAsync(run.Id, CancellationToken.None)).Value!;
        fixture.Clock.Advance(TimeSpan.FromMinutes(3));
        var current = (await service.ReserveAsync(run.Id, CancellationToken.None)).Value!;
        Assert.True(current.ReconciliationOnly);
        Assert.True(current.Fence > late.Fence);
        var pdf = new FormPdfActionOutcomeResponse(FormPdfActionState.Completed,
            [new("es", "fixed/es", "Visita.pdf", "application/pdf", 2, new string('a', 64)),
             new("en", "fixed/en", "Visit.pdf", "application/pdf", 2, new string('b', 64))]);
        var outcome = new FormActionOutcomeResponse(FormActionRunState.Completed, Pdf: pdf);
        Assert.True((await service.CompleteAsync(late, outcome, CancellationToken.None)).IsFailure);
        Assert.Empty(documents.Documents);
        Assert.Empty(files.Files);
        Assert.True((await service.CompleteAsync(current, outcome, CancellationToken.None)).IsSuccess);
        Assert.True((await service.CompleteAsync(current, outcome, CancellationToken.None)).IsSuccess);
        Assert.Equal(2, documents.Documents.Count);
        Assert.Equal(2, files.Files.Count);
        Assert.Equal(FormActionRunState.Completed, run.State);
    }

    [Fact]
    public async Task Two_role_recipients_reviewed_differently_finish_without_partial_retry_and_release_the_next_approval()
    {
        var fixture=new FormActionFixture();var notify=FormActionFixture.Action("NotifyRole") with { RoleId=fixture.Rules.RoleId };
        var approval=FormActionFixture.Action("RequestApproval") with { RoleId=fixture.Rules.RoleId };
        var captured=fixture.Capture([new(Guid.NewGuid(),"Received",[],[notify,approval])]);var first=captured.Record.ActorUserId;var second=Guid.NewGuid();
        fixture.Recipients.People[second]=new(second,"en","Second employee");
        fixture.Rules.Permissions.Permissions[fixture.Rules.User.UserId!.Value]=[BusinessFormsPermissions.RecordsRead,BusinessFormsPermissions.RulesManage];
        await fixture.Recorder.RecordAsync(captured.Record,captured.Snapshot,"Received",CancellationToken.None);
        var dispatch=Dispatch(fixture);var roleRun=fixture.Runs.Runs[0];var successor=fixture.Runs.Runs[1];
        var channel=new FakeFormActionChannel();channel.Statuses[first]=new(ArquitecturaBase.Application.Models.StructuredData.StructuredRecordActionState.Uncertain);channel.Statuses[second]=new(ArquitecturaBase.Application.Models.StructuredData.StructuredRecordActionState.Uncertain);
        var effect=new FormActionEffectService(fixture.Pdf,[channel],NullLogger<FormActionEffectService>.Instance,new ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms.FormRecordResultReaderDouble());
        var workflow=new FormWorkflowService(new(fixture.Runs,new(fixture.Rules.User,fixture.Rules.Permissions,new FakeFormResponseReader()),fixture.Rules.Permissions,[],[]),fixture.Runs,fixture.Rules,new(fixture.Rules.User,fixture.Rules.Permissions,new FakeFormResponseReader()),fixture.Rules.Permissions,fixture.Rules.UnitOfWork,fixture.Clock,NullLogger<FormWorkflowService>.Instance);
        async Task FinishRoleAsync()
        {
            var work=(await dispatch.ReserveAsync(roleRun.Id,CancellationToken.None)).Value;Assert.NotNull(work);
            var outcome=await effect.ExecuteAsync(work,CancellationToken.None);Assert.True((await dispatch.CompleteAsync(work,outcome,CancellationToken.None)).IsSuccess);
        }
        await FinishRoleAsync();Assert.Equal(FormActionRunState.Uncertain,roleRun.State);
        Assert.Null((await dispatch.ReserveAsync(successor.Id,CancellationToken.None)).Value);Assert.Empty(fixture.Runs.Tasks);
        var firstRevision=roleRun.Fence;var firstReviewer=fixture.Rules.User.UserId!.Value;var firstReviewedAt=fixture.Clock.GetUtcNow().UtcDateTime;
        Assert.True((await workflow.ReviewAsync(captured.Record.Id,roleRun.Id,first,firstRevision,true,CancellationToken.None)).IsSuccess);
        await FinishRoleAsync();Assert.Equal(FormActionRunState.Uncertain,roleRun.State);
        Assert.Null((await dispatch.ReserveAsync(successor.Id,CancellationToken.None)).Value);Assert.Empty(fixture.Runs.Tasks);
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));fixture.Rules.User.UserId=second;
        fixture.Rules.Permissions.Permissions[second]=[BusinessFormsPermissions.RecordsRead,BusinessFormsPermissions.RulesManage];
        var secondReviewedAt=fixture.Clock.GetUtcNow().UtcDateTime;
        Assert.True((await workflow.ReviewAsync(captured.Record.Id,roleRun.Id,second,roleRun.Fence,false,CancellationToken.None)).IsSuccess);
        await FinishRoleAsync();Assert.Equal(FormActionRunState.Completed,roleRun.State);Assert.False(roleRun.CanRetry);
        Assert.True(roleRun.RequestRetry(fixture.Clock.GetUtcNow().UtcDateTime).IsSuccess);Assert.Equal(FormActionRunState.Completed,roleRun.State);
        Assert.Equal(new[]{first,second},channel.Reviews.Select(review=>review.RecipientUserId));
        Assert.Equal(2,channel.Reads.Count(user=>user==first));Assert.Empty(channel.Messages);Assert.Empty(channel.Retries);
        var result=FormDraftPolicy.Read<FormActionOutcomeResponse>(roleRun.OutcomeJson!);
        Assert.True(Assert.Single(result.Recipients!,recipient=>recipient.UserId==first).Status.Review!.WasSent);
        Assert.False(Assert.Single(result.Recipients!,recipient=>recipient.UserId==second).Status.Review!.WasSent);
        Assert.All(result.Recipients!,recipient=>Assert.Null(recipient.Status.Receipt));
        Assert.Equal(firstReviewer,result.Recipients!.Single(recipient=>recipient.UserId==first).Status.Review!.ReviewedByUserId);
        Assert.Equal(firstReviewedAt,result.Recipients!.Single(recipient=>recipient.UserId==first).Status.Review!.ReviewedAtUtc);
        Assert.Equal(second,result.Recipients!.Single(recipient=>recipient.UserId==second).Status.Review!.ReviewedByUserId);
        Assert.Equal(secondReviewedAt,result.Recipients!.Single(recipient=>recipient.UserId==second).Status.Review!.ReviewedAtUtc);
        var fence=roleRun.Fence;var updated=roleRun.UpdatedAtUtc;var storedOutcome=roleRun.OutcomeJson;fixture.Rules.User.UserId=firstReviewer;
        Assert.True((await workflow.ReviewAsync(captured.Record.Id,roleRun.Id,first,firstRevision,true,CancellationToken.None)).IsSuccess);
        Assert.Equal(FormActionRunState.Completed,roleRun.State);Assert.Equal(fence,roleRun.Fence);Assert.Equal(updated,roleRun.UpdatedAtUtc);Assert.Equal(storedOutcome,roleRun.OutcomeJson);
        Assert.Equal(2,channel.Reviews.Count);
        Assert.Equal(FormActionErrors.StateConflict,(await workflow.ReviewAsync(captured.Record.Id,roleRun.Id,first,firstRevision,false,CancellationToken.None)).Error);
        Assert.Equal(FormActionErrors.StateConflict,(await workflow.ReviewAsync(captured.Record.Id,roleRun.Id,first,firstRevision+1,true,CancellationToken.None)).Error);
        Assert.Null((await dispatch.ReserveAsync(successor.Id,CancellationToken.None)).Value);
        Assert.Equal(FormActionRunState.Completed,successor.State);Assert.Single(fixture.Runs.Tasks);Assert.Equal(FormRecordState.PendingApproval,captured.Record.State);
    }

    [Fact]
    public async Task A_person_retried_after_a_completed_role_notice_gets_it_alone_without_repeating_the_next_approval()
    {
        var fixture=new FormActionFixture();var notify=FormActionFixture.Action("NotifyRole") with { RoleId=fixture.Rules.RoleId };
        var approval=FormActionFixture.Action("RequestApproval") with { RoleId=fixture.Rules.RoleId };
        var captured=fixture.Capture([new(Guid.NewGuid(),"Received",[],[notify,approval])]);var first=captured.Record.ActorUserId;var second=Guid.NewGuid();
        fixture.Recipients.People[second]=new(second,"es","Second employee");
        fixture.Rules.Permissions.Permissions[fixture.Rules.User.UserId!.Value]=[BusinessFormsPermissions.RecordsRead,BusinessFormsPermissions.RulesManage];
        await fixture.Recorder.RecordAsync(captured.Record,captured.Snapshot,"Received",CancellationToken.None);
        var dispatch=Dispatch(fixture);var roleRun=fixture.Runs.Runs[0];var successor=fixture.Runs.Runs[1];
        var channel=new FakeFormActionChannel();channel.Statuses[second]=new(ArquitecturaBase.Application.Models.StructuredData.StructuredRecordActionState.Failed,"WhatsApp.FormAction.RecipientUnavailable",true);
        var effect=new FormActionEffectService(fixture.Pdf,[channel],NullLogger<FormActionEffectService>.Instance,new ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms.FormRecordResultReaderDouble());
        var workflow=new FormWorkflowService(new(fixture.Runs,new(fixture.Rules.User,fixture.Rules.Permissions,new FakeFormResponseReader()),fixture.Rules.Permissions,[],[]),fixture.Runs,fixture.Rules,new(fixture.Rules.User,fixture.Rules.Permissions,new FakeFormResponseReader()),fixture.Rules.Permissions,fixture.Rules.UnitOfWork,fixture.Clock,NullLogger<FormWorkflowService>.Instance);
        async Task<FormActionWorkResponse> FinishRoleAsync()
        {
            var work=(await dispatch.ReserveAsync(roleRun.Id,CancellationToken.None)).Value;Assert.NotNull(work);
            var outcome=await effect.ExecuteAsync(work,CancellationToken.None);Assert.True((await dispatch.CompleteAsync(work,outcome,CancellationToken.None)).IsSuccess);
            return work;
        }
        await FinishRoleAsync();Assert.Equal(FormActionRunState.Completed,roleRun.State);
        Assert.Null((await dispatch.ReserveAsync(successor.Id,CancellationToken.None)).Value);Assert.Single(fixture.Runs.Tasks);
        Assert.True((await workflow.RetryRecipientAsync(captured.Record.Id,roleRun.Id,second,roleRun.Fence,CancellationToken.None)).IsSuccess);
        var retried=await FinishRoleAsync();Assert.Equal(second,retried.RetryRecipientUserId);
        Assert.Equal(FormActionRunState.Completed,roleRun.State);Assert.Null(roleRun.RetryRecipientUserId);
        Assert.Equal(new[]{second},channel.Retries);Assert.Equal(first,Assert.Single(channel.Messages).RecipientUserId);
        Assert.All(FormDraftPolicy.Read<FormActionOutcomeResponse>(roleRun.OutcomeJson!).Recipients!,recipient=>
            Assert.Equal(ArquitecturaBase.Application.Models.StructuredData.StructuredRecordActionState.Accepted,recipient.Status.State));
        Assert.Null((await dispatch.ReserveAsync(successor.Id,CancellationToken.None)).Value);
        Assert.Equal(FormActionRunState.Completed,successor.State);Assert.Single(fixture.Runs.Tasks);
        Assert.Equal(FormActionErrors.StateConflict,(await workflow.RetryRecipientAsync(captured.Record.Id,roleRun.Id,second,roleRun.Fence,CancellationToken.None)).Error);
    }

    [Fact]
    public async Task An_oversized_role_message_does_not_block_other_people_or_the_next_approval()
    {
        var fixture=new FormActionFixture();var role=FormActionFixture.Action("NotifyRole") with{RoleId=fixture.Rules.RoleId,Text=new Dictionary<string,string>{{"es","{Visita}"},{"en","Short message"}}};
        var approval=FormActionFixture.Action("RequestApproval") with{RoleId=fixture.Rules.RoleId};
        var captured=fixture.Capture([new(Guid.NewGuid(),"Received",[],[role,approval])],new string('x',4097));
        var oversized=Guid.NewGuid();fixture.Recipients.People[oversized]=new(oversized,"es","Oversized recipient");
        await fixture.Recorder.RecordAsync(captured.Record,captured.Snapshot,"Received",CancellationToken.None);
        var dispatch=Dispatch(fixture);var work=(await dispatch.ReserveAsync(fixture.Runs.Runs[0].Id,CancellationToken.None)).Value;Assert.NotNull(work);
        var channel=new FakeFormActionChannel();var effect=new FormActionEffectService(fixture.Pdf,[channel],NullLogger<FormActionEffectService>.Instance,new ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms.FormRecordResultReaderDouble());
        var result=await effect.ExecuteAsync(work,CancellationToken.None);
        Assert.Equal(FormActionRunState.Completed,result.State);Assert.Equal(captured.Record.ActorUserId,Assert.Single(channel.Messages).RecipientUserId);
        var failed=Assert.Single(result.Recipients!,recipient=>recipient.UserId==oversized);Assert.Equal(FormActionErrors.MessageTooLong.Code,failed.Status.FailureCode);
        Assert.Equal(ArquitecturaBase.Application.Models.StructuredData.StructuredRecordActionState.Failed,failed.Status.State);
        Assert.Empty(Assert.Single(work.Snapshot.Recipients,recipient=>recipient.UserId==oversized).Body);
        Assert.True((await dispatch.CompleteAsync(work,result,CancellationToken.None)).IsSuccess);
        Assert.Null((await dispatch.ReserveAsync(fixture.Runs.Runs[1].Id,CancellationToken.None)).Value);Assert.Single(fixture.Runs.Tasks);
    }
    [Fact]
    public async Task A_role_without_installed_channels_records_each_failure_and_releases_the_next_approval()
    {
        var fixture=new FormActionFixture();var role=FormActionFixture.Action("NotifyRole") with{RoleId=fixture.Rules.RoleId};
        var approval=FormActionFixture.Action("RequestApproval") with{RoleId=fixture.Rules.RoleId};
        var captured=fixture.Capture([new(Guid.NewGuid(),"Received",[],[role,approval])]);var other=Guid.NewGuid();fixture.Recipients.People[other]=new(other,"es","Other employee");
        await fixture.Recorder.RecordAsync(captured.Record,captured.Snapshot,"Received",CancellationToken.None);
        var dispatch=Dispatch(fixture);var work=(await dispatch.ReserveAsync(fixture.Runs.Runs[0].Id,CancellationToken.None)).Value;Assert.NotNull(work);
        var effect=new FormActionEffectService(fixture.Pdf,[],NullLogger<FormActionEffectService>.Instance,new ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms.FormRecordResultReaderDouble());var result=await effect.ExecuteAsync(work,CancellationToken.None);
        Assert.Equal(FormActionRunState.Completed,result.State);Assert.False(result.CanRetry);
        Assert.Equal(2,result.Recipients!.Count);Assert.All(result.Recipients!,recipient=>
        {Assert.Null(recipient.ChannelId);Assert.Equal(FormActionErrors.ChannelUnavailable.Code,recipient.Status.FailureCode);Assert.Equal(ArquitecturaBase.Application.Models.StructuredData.StructuredRecordActionState.Failed,recipient.Status.State);});
        Assert.True((await dispatch.CompleteAsync(work,result,CancellationToken.None)).IsSuccess);
        Assert.Null((await dispatch.ReserveAsync(fixture.Runs.Runs[1].Id,CancellationToken.None)).Value);Assert.Single(fixture.Runs.Tasks);
    }
    [Fact]
    public async Task A_role_deleted_after_the_event_was_recorded_fails_visibly_without_a_task_or_pending_response()
    {
        var fixture = new FormActionFixture();
        var rule = new FormRule(Guid.NewGuid(), "Received", [], [FormActionFixture.Action("RequestApproval") with { RoleId = fixture.Rules.RoleId }]);
        var captured = fixture.Capture([rule]);
        await fixture.Recorder.RecordAsync(captured.Record, captured.Snapshot, "Received", CancellationToken.None);
        var run = Assert.Single(fixture.Runs.Runs);
        var roleReads = 0;
        var boundary = new FakeUnitOfWork { OnCommit = () =>
        {
            Assert.Equal(FormActionRunState.Failed, run.State);
            Assert.Equal(FormRuleErrors.RoleUnavailable.Code, run.FailureCode);
            Assert.Equal(FormRecordState.Received, captured.Record.State);
            Assert.Empty(fixture.Runs.Tasks);
        }};
        fixture.Rules.BeforeLock = () => fixture.Rules.RoleAvailable = false;
        fixture.Rules.BeforeRolesReturn = () => { roleReads++; Assert.True(boundary.InTransaction); };
        var result = await Dispatch(fixture, boundary).ReserveAsync(run.Id, CancellationToken.None);
        Assert.True(result.IsSuccess);
        Assert.Null(result.Value);
        Assert.Equal(1, roleReads);
        Assert.Equal(FormActionRunState.Failed, run.State);
        Assert.Equal(FormRuleErrors.RoleUnavailable.Code, run.FailureCode);
        Assert.False(run.CanRetry);
        Assert.Equal(FormRecordState.Received, captured.Record.State);
        Assert.Empty(fixture.Runs.Tasks);
        Assert.Equal(1, boundary.Transactions);
        Assert.Equal(1, boundary.Commits);
        Assert.Equal(0, boundary.Rollbacks);
        Assert.Equal(0, fixture.Pdf.Prepared);
        Assert.Empty(fixture.Pdf.Executed);
    }

    [Fact]
    public async Task A_copy_is_recorded_after_its_issuance_in_the_original_language_with_the_document_of_that_issuance()
    {
        var fixture = new FormActionFixture();
        var issue = FormActionFixture.Action("IssueDocument") with { IssuerId = "test.issuer" };
        var copy = FormActionFixture.Action("SendCopy") with
        {
            Text = new Dictionary<string, string> { ["es"] = "Te mandamos {número}: {result:test.issuer.number}.", ["en"] = "Here is {number}." },
        };
        var (record, snapshot) = fixture.Capture([new FormRule(Guid.NewGuid(), "Received", [], [issue, FormActionFixture.Action(includePdf: true), copy])]);

        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);

        var issued = fixture.Runs.Runs.Single(run => run.Kind == "IssueDocument");
        var sent = FormDraftPolicy.Read<FormActionSnapshot>(fixture.Runs.Runs.Single(run => run.Kind == "SendCopy").SnapshotJson);
        Assert.Equal((issued.Id, "test.issuer"), (sent.PdfRunId, sent.IssuerId));
        Assert.Equal("Te mandamos VIS-000001: " + FormActionResultTokenPolicy.Mark("result:test.issuer.number") + ".", sent.CopyBody);
        Assert.Empty(sent.Recipients);
    }

    [Fact]
    public async Task A_copy_is_queued_by_email_in_the_commit_that_completes_its_run_and_a_full_queue_leaves_it_to_retry()
    {
        var fixture = new FormActionFixture();
        var emails = new FakeEmailQueue();
        var service = Dispatch(fixture, emails: emails);
        var issue = FormActionFixture.Action("IssueDocument") with { IssuerId = "test.issuer" };
        var copy = FormActionFixture.Action("SendCopy") with { Text = new Dictionary<string, string> { ["es"] = "Te mandamos tu comprobante." } };
        var (record, snapshot) = fixture.Capture([new FormRule(Guid.NewGuid(), "Received", [], [issue, copy])]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var issued = fixture.Runs.Runs.Single(run => run.Kind == "IssueDocument");
        var reserved = issued.Reserve(fixture.Clock.GetUtcNow().UtcDateTime, TimeSpan.FromMinutes(2)).Value;
        issued.RecordOutcome(reserved.Fence, fixture.Clock.GetUtcNow().UtcDateTime, FormActionRunState.Completed, null, false,
            FormDraftPolicy.Serialize(new FormActionOutcomeResponse(FormActionRunState.Completed, Issue: new StructuredIssueResponse(StructuredIssueState.Issued,
                Document: new StructuredRecordActionDocument("issued/1.pdf", "Factura C 0004-00000012.pdf", "application/pdf", 4, new string('a', 64))))));
        var run = fixture.Runs.Runs.Single(item => item.Kind == "SendCopy");

        var work = (await service.ReserveAsync(run.Id, CancellationToken.None)).Value!;
        Assert.Equal(("issued/1.pdf", "test.issuer"), (work.PdfArtifacts[0].StorageKey, work.Snapshot.IssuerId));
        emails.Accepts = false;
        var email = new EmailMessage("cliente@example.com", "Factura C 0004-00000012", "<p>Hola</p>", "Hola");
        Assert.True((await service.CompleteAsync(work, new(FormActionRunState.Completed) { Email = email }, CancellationToken.None)).IsSuccess);
        Assert.Equal((FormActionRunState.Failed, FormActionErrors.CopyNotQueued.Code, true), (run.State, run.FailureCode, run.CanRetry));

        emails.Accepts = true;
        Assert.True(run.RequestRetry(fixture.Clock.GetUtcNow().UtcDateTime).IsSuccess);
        var retried = (await service.ReserveAsync(run.Id, CancellationToken.None)).Value!;
        Assert.True((await service.CompleteAsync(retried, new(FormActionRunState.Completed) { Email = email }, CancellationToken.None)).IsSuccess);
        Assert.True((await service.CompleteAsync(retried, new(FormActionRunState.Completed) { Email = email }, CancellationToken.None)).IsSuccess);
        Assert.Equal(FormActionRunState.Completed, run.State);
        Assert.Same(email, Assert.Single(emails.Messages));
        Assert.DoesNotContain("cliente@example.com", run.OutcomeJson, StringComparison.Ordinal);
    }

    // «No emitir» in the review of an issuance (falla 8): once its issuer confirms the issuance is cancelled, the response is voided
    // with «No se emitió» (in the language it was loaded in) in the name of who decided, in the commit of the run, and its open
    // approval closes. A decision its issuer refused (a newer revision) and a cancellation nobody decided void nothing.
    [Fact]
    public async Task Not_issuing_in_the_review_voids_the_response_once_its_issuer_cancels_the_issuance()
    {
        var fixture = new FormActionFixture();
        var service = Dispatch(fixture);
        var issue = FormActionFixture.Action("IssueDocument") with { IssuerId = "test.issuer" };
        var (record, snapshot) = fixture.Capture([new FormRule(Guid.NewGuid(), "Received", [], [issue])], presentationCulture: "en");
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var run = Assert.Single(fixture.Runs.Runs);
        var now = fixture.Clock.GetUtcNow().UtcDateTime;
        fixture.Runs.AddTask(BusinessFormTask.Open(record.DefinitionId, record.Id, record.RuleSetId!.Value, Guid.NewGuid(), fixture.Rules.RoleId, record.ActorUserId, now));
        var reviewer = Guid.NewGuid();
        var inReview = new FormActionOutcomeResponse(FormActionRunState.Uncertain, "test.issuer.numberTaken", Issue: new(StructuredIssueState.NeedsReview, Revision: 3));
        Assert.True((await service.CompleteAsync((await service.ReserveAsync(run.Id, CancellationToken.None)).Value!, inReview, CancellationToken.None)).IsSuccess);

        Assert.True(run.RequestIssueReview(run.Fence, false, reviewer, now).IsSuccess);
        Assert.True((await service.CompleteAsync((await service.ReserveAsync(run.Id, CancellationToken.None)).Value!, inReview, CancellationToken.None)).IsSuccess);
        Assert.Equal(FormRecordState.Received, record.State);

        Assert.True(run.RequestIssueReview(run.Fence, false, reviewer, now).IsSuccess);
        var cancelled = new FormActionOutcomeResponse(FormActionRunState.Failed, FormActionErrors.NotIssued.Code, Issue: new(StructuredIssueState.Cancelled));
        Assert.True((await service.CompleteAsync((await service.ReserveAsync(run.Id, CancellationToken.None)).Value!, cancelled, CancellationToken.None)).IsSuccess);

        Assert.Equal((FormRecordState.Voided, reviewer, FormActionErrors.NotIssued.Code), (record.State, record.VoidedByUserId, record.VoidReasonCode));
        Assert.Equal((FormActionRunState.Failed, FormActionErrors.NotIssued.Code), (run.State, run.FailureCode));
        Assert.Equal(FormTaskState.Closed, Assert.Single(fixture.Runs.Tasks).State);

        var other = new FormActionFixture();
        var (standing, captured) = other.Capture([new FormRule(Guid.NewGuid(), "Received", [], [issue])]);
        await other.Recorder.RecordAsync(standing, captured, "Received", CancellationToken.None);
        var dispatch = Dispatch(other);
        var otherRun = Assert.Single(other.Runs.Runs);
        Assert.True((await dispatch.CompleteAsync((await dispatch.ReserveAsync(otherRun.Id, CancellationToken.None)).Value!, cancelled, CancellationToken.None)).IsSuccess);
        Assert.Equal(FormRecordState.Received, standing.State);
    }

    // A response voided twice: the app voided it while «¿La emito?» waited (a reversal of that issuance) and its author tapped «No
    // emitir» first. The reversal that ends after it completes instead of failing and being retried forever, keeps the first void
    // and releases the issuance that waited for the author, which then ends «No aplica».
    [Fact]
    public async Task A_reversal_that_ends_on_a_response_already_voided_completes_and_releases_the_issuance_waiting_for_its_author()
    {
        var fixture = new FormActionFixture();
        var service = Dispatch(fixture);
        var issue = FormActionFixture.Action("IssueDocument") with { IssuerId = "test.issuer" };
        var (record, snapshot) = fixture.Capture([new FormRule(Guid.NewGuid(), "Received", [], [issue])]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var issued = Assert.Single(fixture.Runs.Runs);
        var now = fixture.Clock.GetUtcNow().UtcDateTime;
        var waiting = new FormActionOutcomeResponse(FormActionRunState.Uncertain, FormActionErrors.AwaitingConfirmation.Code, IssuePreview: new(null, "Juana Pérez", "3101.5"));
        Assert.True((await service.CompleteAsync((await service.ReserveAsync(issued.Id, CancellationToken.None)).Value!, waiting, CancellationToken.None)).IsSuccess);
        var reversal = BusinessFormActionRun.Create(record.DefinitionId, record.Id, record.RuleSetId!.Value, issued.RuleId, Guid.NewGuid(), "Voided",
            "IssueDocument", 0, null, "", true, now);
        reversal.SealSnapshot(FormDraftPolicy.Serialize(new FormActionSnapshot(null, null, null, [], null, "test.issuer", issued.Id, "Se cargó mal", Guid.NewGuid())));
        fixture.Runs.Add(reversal);
        Assert.True(record.VoidFor(record.ActorUserId, FormActionErrors.NotIssued.Code, now).IsSuccess);

        var completed = await service.CompleteAsync((await service.ReserveAsync(reversal.Id, CancellationToken.None)).Value!,
            new(FormActionRunState.NotApplicable), CancellationToken.None);

        Assert.True(completed.IsSuccess);
        Assert.Equal(FormActionRunState.NotApplicable, reversal.State);
        Assert.Equal((record.ActorUserId, FormActionErrors.NotIssued.Code), (record.VoidedByUserId!.Value, record.VoidReasonCode));
        Assert.Equal(FormActionRunState.Running, issued.State);
    }

    // H7: an issuance issued before its document shows its result at once (the number and the CAE) and keeps it once; the
    // document joins the response when it is there.
    [Fact]
    public async Task The_result_of_an_issuance_is_kept_once_when_issued_and_its_document_when_it_is_there()
    {
        var fixture = new FormActionFixture();
        var results = new CountedResults();
        var documents = new MemoryFormDocumentRepository();
        var service = Dispatch(fixture, documents: documents, results: results);
        var issue = FormActionFixture.Action("IssueDocument") with { IssuerId = "test.issuer" };
        var (record, snapshot) = fixture.Capture([new FormRule(Guid.NewGuid(), "Received", [], [issue])]);
        await fixture.Recorder.RecordAsync(record, snapshot, "Received", CancellationToken.None);
        var run = Assert.Single(fixture.Runs.Runs);
        var result = new StructuredRecordResult("test.issuer", new Dictionary<string, string> { ["es"] = "Comprobante" },
            [new StructuredRecordResultValue("number", new Dictionary<string, string> { ["es"] = "Número" }, StructuredRecordResultField.Text, "0004-00000012")]);
        var waiting = new FormActionOutcomeResponse(FormActionRunState.Running,
            Issue: new StructuredIssueResponse(StructuredIssueState.Issued, Result: result) { DocumentPending = true });

        Assert.True((await service.CompleteAsync((await service.ReserveAsync(run.Id, CancellationToken.None)).Value!, waiting, CancellationToken.None)).IsSuccess);
        Assert.Equal((FormActionRunState.Running, 1), (run.State, results.Added));

        var issued = new FormActionOutcomeResponse(FormActionRunState.Completed, Issue: new StructuredIssueResponse(StructuredIssueState.Issued, Result: result,
            Document: new StructuredRecordActionDocument("issued/1.pdf", "Factura C 0004-00000012.pdf", "application/pdf", 4, new string('a', 64))));
        fixture.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True((await service.CompleteAsync((await service.ReserveAsync(run.Id, CancellationToken.None)).Value!, issued, CancellationToken.None)).IsSuccess);

        Assert.Equal((FormActionRunState.Completed, 1, 1), (run.State, results.Added, documents.Documents.Count));
    }

    private static FormActionDispatchService Dispatch(FormActionFixture fixture, FakeUnitOfWork? boundary = null,
        MemoryFormDocumentRepository? documents = null, MemoryStoredFileRepository? files = null, FakeEmailQueue? emails = null,
        IFormRecordResultRepository? results = null) =>
        new(fixture.Runs, fixture.Runs, fixture.Rules, new FormActionRoleGuard(fixture.Rules, fixture.Recipients), boundary ?? fixture.Rules.UnitOfWork,
            new FormActionOutcomeRecorder(new FormPdfDocumentRecorder(documents ?? new(), files ?? new()),
                new FormRecordResultRecorder(results ?? new IgnoredResults(), fixture.Clock), fixture.Runs,
                new FormIssuedCatalogItemRecorder(null!, null!, null!, null!, null!), emails ?? new FakeEmailQueue(), new FormRecordVoidRecorder(fixture.Runs)),
            fixture.Clock, NullLogger<FormActionDispatchService>.Instance);

    private sealed class IgnoredResults : IFormRecordResultRepository
    {
        public void Add(BusinessFormRecordResult result) { }
    }

    private sealed class CountedResults : IFormRecordResultRepository
    {
        public int Added { get; private set; }
        public void Add(BusinessFormRecordResult result) => Added++;
    }
}
