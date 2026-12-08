using System.Text.Json;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;
internal sealed class FormActionRunReader(ApplicationDbContext db,TimeProvider timeProvider):IFormActionRunReader
{
    public async Task<IReadOnlyList<Guid>> ListExistingPdfRunIdsAsync(IReadOnlyList<Guid> runIds, CancellationToken cancellationToken) =>
        await db.Set<BusinessFormActionRun>().AsNoTracking().Where(run => runIds.Contains(run.Id) && run.Kind == "GeneratePdf"
            && db.Set<BusinessFormRecord>().Any(record => record.Id == run.RecordId)).Select(run => run.Id).ToArrayAsync(cancellationToken);
    public async Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc,CancellationToken cancellationToken)
    {
        var due=await db.Set<BusinessFormActionRun>().AsNoTracking()
            .Where(run=>FormActionKinds.Known.Contains(run.Kind)&&(run.State==FormActionRunState.Waiting||run.State==FormActionRunState.Running)
                &&(run.LeaseExpiresAtUtc==null||run.LeaseExpiresAtUtc<=nowUtc)&&(run.NextCheckAtUtc==null||run.NextCheckAtUtc<=nowUtc)
                &&(run.DependsOnRunId==null||db.Set<BusinessFormActionRun>().Any(previous=>previous.Id==run.DependsOnRunId
                    &&(previous.State==FormActionRunState.Completed||previous.State==FormActionRunState.NotApplicable))))
            .OrderBy(run=>run.NextCheckAtUtc??run.AcceptedAtUtc).ThenBy(run=>run.AcceptedAtUtc).ThenBy(run=>run.Id).Select(run=>run.Id).Take(100).ToArrayAsync(cancellationToken);
        if(due.Length>=100)return due;
        // F2: an action that stopped its rule and was not announced yet comes back to the worker, which tells whoever loaded the response.
        var stalled=await db.Set<BusinessFormActionRun>().AsNoTracking().Where(BusinessFormActionRun.UnnoticedStall).Where(run=>FormActionKinds.Known.Contains(run.Kind))
            .OrderBy(run=>run.UpdatedAtUtc).ThenBy(run=>run.Id).Select(run=>run.Id).Take(100-due.Length).ToArrayAsync(cancellationToken);
        return [..due,..stalled];
    }
    public async Task<DateTime?> FindNextDueAtAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        var candidates = await db.Set<BusinessFormActionRun>().AsNoTracking()
            .Where(run => FormActionKinds.Known.Contains(run.Kind)
                && (run.State == FormActionRunState.Waiting || run.State == FormActionRunState.Running)
                && (run.DependsOnRunId == null || db.Set<BusinessFormActionRun>().Any(previous => previous.Id == run.DependsOnRunId
                    && (previous.State == FormActionRunState.Completed || previous.State == FormActionRunState.NotApplicable))))
            .Select(run => new { run.LeaseExpiresAtUtc, run.NextCheckAtUtc })
            .ToArrayAsync(cancellationToken);

        DateTime? earliest = null;
        foreach (var row in candidates)
        {
            var due = nowUtc;
            if (row.LeaseExpiresAtUtc is { } lease && lease > due)
            {
                due = lease;
            }

            if (row.NextCheckAtUtc is { } next && next > due)
            {
                due = next;
            }

            if (earliest is null || due < earliest.Value)
            {
                earliest = due;
            }

            if (earliest <= nowUtc)
            {
                return nowUtc;
            }
        }

        if (earliest is not null)
        {
            return earliest;
        }

        var hasStall = await db.Set<BusinessFormActionRun>().AsNoTracking()
            .Where(BusinessFormActionRun.UnnoticedStall)
            .AnyAsync(run => FormActionKinds.Known.Contains(run.Kind), cancellationToken);
        return hasStall ? nowUtc.AddSeconds(30) : null;
    }
    public async Task<FormIssueConfirmationResponse?> FindIssueConfirmationAsync(Guid recordId,Guid actorUserId,CancellationToken cancellationToken)
    {
        var waiting=FormActionErrors.AwaitingConfirmation.Code;
        var row=await db.Set<BusinessFormActionRun>().AsNoTracking().Where(run=>run.RecordId==recordId&&run.Kind=="IssueDocument"
                &&run.State==FormActionRunState.Uncertain&&run.FailureCode==waiting
                &&db.Set<BusinessFormRecord>().Any(record=>record.Id==recordId&&record.ActorUserId==actorUserId
                    &&record.State!=FormRecordState.Voided&&record.ReplacedByRecordId==null))
            .OrderBy(run=>run.AcceptedAtUtc).Select(run=>new{run.Id,run.OutcomeJson}).FirstOrDefaultAsync(cancellationToken);
        if(row is null)return null;
        var preview=row.OutcomeJson is null?null:JsonSerializer.Deserialize<FormActionOutcomeResponse>(row.OutcomeJson,JsonSerializerOptions.Web)?.IssuePreview;
        return new FormIssueConfirmationResponse(row.Id,preview?.Document,preview?.Receiver,preview?.Total){Info=preview?.Info,Date=preview?.Date,Amounts=preview?.Amounts,FailureCode=preview?.FailureCode};
    }
    public async Task<FormWorkflowResponse?> FindWorkflowAsync(Guid recordId,CancellationToken cancellationToken)
    {
        var record=await db.Set<BusinessFormRecord>().AsNoTracking().Where(record=>record.Id==recordId).Select(record=>new{record.Id,record.State,
            Revision=db.Set<BusinessFormRuleSet>().Where(rules=>rules.Id==record.RuleSetId).Select(rules=>(long?)rules.Revision).SingleOrDefault()}).SingleOrDefaultAsync(cancellationToken);
        if(record is null)return null;var now=timeProvider.GetUtcNow().UtcDateTime;
        var task=await db.Set<BusinessFormTask>().AsNoTracking().Where(task=>task.RecordId==recordId)
            .Select(task=>new FormWorkflowTaskResponse(task.Id,task.RoleId,task.Revision,task.State.ToString(),
                db.Roles.Where(role=>role.Id==task.RoleId).Select(role=>role.Name).FirstOrDefault(),task.DecidedAtUtc,
                task.DecidedByUserId==null?null:new FormAuthorResponse(task.DecidedByUserId.Value,
                    db.Users.Where(user=>user.Id==task.DecidedByUserId).Select(user=>user.DisplayName).FirstOrDefault()),task.Reason,task.RequestedAtUtc)).SingleOrDefaultAsync(cancellationToken);
        var rows=await db.Set<BusinessFormActionRun>().AsNoTracking().Where(run=>run.RecordId==recordId).OrderBy(run=>run.AcceptedAtUtc)
            .ThenBy(run=>run.Event=="Received"?0:1).ThenBy(run=>run.RuleId).ThenBy(run=>run.Order)
            .Select(run=>new { Response=new FormActionRunResponse(run.Id,run.RuleId,run.Kind,run.Event,run.Order,run.State.ToString(),run.FailureCode,null,
                run.State==FormActionRunState.Uncertain||run.State==FormActionRunState.Running&&run.LeaseExpiresAtUtc<=now,
                run.State==FormActionRunState.Failed&&run.CanRetry,run.AcceptedAtUtc,run.UpdatedAtUtc,run.CompletedAtUtc,
                run.Fence,Array.Empty<FormActionRecipientResponse>()),run.OutcomeJson,run.DeliveryReviewRecipientUserId,run.DeliveryReviewWasSent,
                run.DeliveryReviewedAtUtc,run.DeliveryReviewedByUserId,run.LastRequestKind,run.LastRequestedByUserId,run.LastRequestedAtUtc,
                NoticeSnapshot=run.Kind=="NotifyRole"?run.SnapshotJson:null }).ToArrayAsync(cancellationToken);
        var outcomes=rows.Select(row=>row.OutcomeJson is null?null:JsonSerializer.Deserialize<FormActionOutcomeResponse>(row.OutcomeJson,JsonSerializerOptions.Web)).ToArray();
        // VF2-A: a notice to a role names the role its run sealed, with its current name like the task's role.
        var noticeRoles=rows.Select(row=>row.NoticeSnapshot is null?null:JsonSerializer.Deserialize<FormActionSnapshot>(row.NoticeSnapshot,JsonSerializerOptions.Web)?.NoticeRoleId).ToArray();
        var roleIds=noticeRoles.OfType<Guid>().Distinct().ToArray();
        var roleNames=roleIds.Length==0?new Dictionary<Guid,string?>():await db.Roles.AsNoTracking().Where(role=>roleIds.Contains(role.Id))
            .ToDictionaryAsync(role=>role.Id,role=>role.Name,cancellationToken);
        var reviewers=outcomes.SelectMany(outcome=>outcome?.Recipients??[]).Where(recipient=>recipient.Status.Review is not null)
            .Select(recipient=>recipient.Status.Review!.ReviewedByUserId).Concat(rows.Where(row=>row.DeliveryReviewedByUserId!=null).Select(row=>row.DeliveryReviewedByUserId!.Value))
            .Concat(rows.Where(row=>row.LastRequestedByUserId!=null).Select(row=>row.LastRequestedByUserId!.Value)).Distinct().ToArray();
        var names=await db.Users.AsNoTracking().Where(user=>reviewers.Contains(user.Id)).Select(user=>new{user.Id,user.DisplayName}).ToDictionaryAsync(user=>user.Id,user=>user.DisplayName,cancellationToken);
        // An issuance as its issuer last said it: failed, what the provider said; running while it waits for the provider, why,
        // when it tries again and how many times it tried.
        var failed=rows.Select((row,index)=>row.Response.State=="Failed"?outcomes[index]?.Issue:null).ToArray();
        var waiting=rows.Select((row,index)=>row.Response.State=="Running"&&outcomes[index]?.Issue is {State:StructuredIssueState.Pending,WaitingForProvider:true} issue
            ?issue:null).ToArray();
        // Only an issuance its issuer left in review can be reviewed (Application adds who may), never one that waits for whoever
        // loaded it («¿La emito?»).
        var actions=rows.Select((row,index)=>row.Response with{ReasonCode=row.Response.ReasonCode??waiting[index]?.FailureCode,Reason=failed[index]?.FailureDetail,
            CanReview=row.Response.Kind=="IssueDocument"&&row.Response.State=="Uncertain"&&outcomes[index]?.Issue?.State==StructuredIssueState.NeedsReview,
            // In review, the texts its issuer gave for it, so the core never names the issuer nor its reasons.
            Review=row.Response.State=="Uncertain"?outcomes[index]?.Issue?.ReviewText:null,
            LastRequest=row.LastRequestKind is null||row.LastRequestedAtUtc is null?null:new(row.LastRequestKind,row.LastRequestedByUserId is {} requester?new(requester,names.GetValueOrDefault(requester)):null,row.LastRequestedAtUtc.Value),
            NextAttemptAtUtc=waiting[index]?.NextCheckAtUtc,Attempts=waiting[index]?.Attempts,
            RoleName=noticeRoles[index] is {} roleId?roleNames.GetValueOrDefault(roleId):null,Recipients=(outcomes[index]?.Recipients??[]).Select(recipient=>
        {
            var review=recipient.Status.Review;
            if(row.DeliveryReviewRecipientUserId==recipient.UserId&&row.DeliveryReviewWasSent is {} decision)
                review=new StructuredRecordActionReview(row.Response.Revision,decision,row.DeliveryReviewedByUserId!.Value,row.DeliveryReviewedAtUtc!.Value);
            return new FormActionRecipientResponse(new(recipient.UserId,recipient.DisplayName),recipient.ChannelId,recipient.Status.State.ToString(),recipient.Status.FailureCode,null,
                row.Response.State=="Uncertain"&&recipient.Status.State==StructuredRecordActionState.Uncertain,
                recipient.Status.State==StructuredRecordActionState.Failed&&recipient.Status.CanRetry,recipient.Status.Receipt?.DeliveredAtUtc,recipient.Status.Receipt?.ReadAtUtc,review is null?null:new(review.WasSent,review.ReviewedAtUtc,new(review.ReviewedByUserId,names.GetValueOrDefault(review.ReviewedByUserId))));
        }).ToArray()}).ToArray();
        var documents=await (from document in db.Set<BusinessFormDocument>().AsNoTracking() where document.RecordId==recordId
            join file in db.Set<StoredFile>().AsNoTracking() on document.FileId equals file.Id
            orderby document.CreatedAtUtc,document.Id select new FormWorkflowDocumentResponse(document.Id,document.Culture,file.Name,file.Size,document.CreatedAtUtc) { RunId = document.RunId }).ToArrayAsync(cancellationToken);
        return new(record.Id,record.State.ToString(),record.Revision,task,actions,documents);
    }
}
