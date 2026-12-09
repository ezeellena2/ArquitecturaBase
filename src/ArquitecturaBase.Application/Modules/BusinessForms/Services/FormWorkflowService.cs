using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;
internal sealed class FormWorkflowService(FormWorkflowReadPolicy readPolicy,IFormActionRunRepository runs,IFormDraftRepository drafts,
    FormRecordAccessGuard access,IPermissionService permissions,IUnitOfWork unitOfWork,TimeProvider timeProvider,ILogger<FormWorkflowService> logger):IFormWorkflowService
{
    public Task<Result<FormWorkflowResponse>> GetAsync(Guid recordId,CancellationToken cancellationToken)=>
        OperationLog.RunAsync<Result<FormWorkflowResponse>>(logger,"ReadFormWorkflow",()=>readPolicy.ReadAsync(recordId,cancellationToken));
    public Task<Result<FormWorkflowResponse>> RetryAsync(Guid recordId,Guid runId,CancellationToken cancellationToken)=>
        OperationLog.RunAsync<Result<FormWorkflowResponse>>(logger,"RetryFormAction",()=>ChangeAsync(recordId,runId,true,cancellationToken));
    public Task<Result<FormWorkflowResponse>> RetryRecipientAsync(Guid recordId,Guid runId,Guid recipientUserId,long expectedRevision,CancellationToken cancellationToken)=>
        OperationLog.RunAsync<Result<FormWorkflowResponse>>(logger,"RetryFormActionRecipient",()=>ChangeAsync(recordId,runId,true,cancellationToken,null,expectedRevision,recipientUserId,true));
    public Task<Result<FormWorkflowResponse>> ConsultAsync(Guid recordId,Guid runId,CancellationToken cancellationToken)=>
        OperationLog.RunAsync<Result<FormWorkflowResponse>>(logger,"ConsultFormAction",()=>ChangeAsync(recordId,runId,false,cancellationToken));
    // Without a person, the review is of an issuance: wasSent says whether to proceed.
    public Task<Result<FormWorkflowResponse>> ReviewAsync(Guid recordId,Guid runId,Guid? recipientUserId,long expectedRevision,bool wasSent,CancellationToken cancellationToken)=>
        OperationLog.RunAsync<Result<FormWorkflowResponse>>(logger,"ReviewFormAction",()=>ChangeAsync(recordId,runId,false,cancellationToken,wasSent,expectedRevision,recipientUserId??Guid.Empty,issue:recipientUserId is null));
    private async Task<Result<FormWorkflowResponse>> ChangeAsync(Guid recordId,Guid runId,bool retry,CancellationToken cancellationToken,bool? wasSent=null,long expectedRevision=0,Guid recipientUserId=default,bool onlyRecipient=false,bool issue=false)
    {
        var actor=await access.CheckAsync(cancellationToken);if(actor.IsFailure)return actor.Error;
        if(!await permissions.HasPermissionAsync(actor.Value,BusinessFormsPermissions.RulesManage,cancellationToken))return FormDefinitionErrors.Forbidden;
        var changed=await unitOfWork.ExecuteInTransactionAsync(async ct=>
        {
            var definitionId=await runs.FindDefinitionIdAsync(runId,ct);
            if(definitionId is {} targetDefinitionId)await drafts.LockDefinitionAsync(targetDefinitionId,ct);
            if(!await access.StillAllowedAsync(actor.Value,ct)||!await permissions.HasPermissionAsync(actor.Value,BusinessFormsPermissions.RulesManage,ct))return Result.Failure(FormDefinitionErrors.Forbidden);
            if(definitionId is null)return Result.Failure(FormActionErrors.NotFound);
            var run=await runs.GetAsync(runId,ct);if(run is null||run.RecordId!=recordId)return Result.Failure(FormActionErrors.NotFound);
            var now=timeProvider.GetUtcNow().UtcDateTime;
            Result outcome;
            if(issue)
            {
                // Deciding on an issuance takes, besides managing the rules, the permission its issuer asks for. A notice is
                // reviewed for one of its people: without one, the request lacks its recipient.
                if(run.Kind!="IssueDocument")return Result.Failure(FieldErrors.Validation("recipientUserId",ValidationMessages.Required));
                var permission=readPolicy.ReviewPermission(FormDraftPolicy.Read<FormActionSnapshot>(run.SnapshotJson).IssuerId);
                if(permission is null||!await permissions.HasPermissionAsync(actor.Value,permission,ct))return Result.Failure(FormDefinitionErrors.Forbidden);
                // Only what its issuer left in review: never one that waits for whoever loaded it («¿La emito?»). A decision
                // already taken is a replay.
                var replay=run.DeliveryReviewRecipientUserId is null&&run.DeliveryReviewExpectedRevision==expectedRevision
                    &&run.DeliveryReviewWasSent==wasSent&&run.DeliveryReviewedByUserId==actor.Value;
                if(!replay&&!FormWorkflowReadPolicy.InReview(run.OutcomeJson))return Result.Failure(FormActionErrors.StateConflict);
                outcome=run.RequestIssueReview(expectedRevision,wasSent!.Value,actor.Value,now);
            }
            else if(wasSent is {} decision)
            {
                var snapshot=FormDraftPolicy.Read<FormActionSnapshot>(run.SnapshotJson);
                if(!snapshot.Recipients.Any(recipient=>recipient.UserId==recipientUserId))return Result.Failure(FormActionErrors.StateConflict);
                var replay=run.DeliveryReviewRecipientUserId==recipientUserId&&run.DeliveryReviewExpectedRevision==expectedRevision
                    &&run.DeliveryReviewWasSent==decision&&run.DeliveryReviewedByUserId==actor.Value;
                var recipients=run.OutcomeJson is null?null:FormDraftPolicy.Read<FormActionOutcomeResponse>(run.OutcomeJson).Recipients;
                if(recipients?.Any(recipient=>recipient.UserId==recipientUserId&&recipient.Status.Review is {} review
                    &&review.ExpectedRevision==expectedRevision&&review.WasSent==decision&&review.ReviewedByUserId==actor.Value)==true)
                    return Result.Success();
                if(!replay&&recipients?.Any(recipient=>recipient.UserId==recipientUserId&&recipient.Status.State==ArquitecturaBase.Application.Models.StructuredData.StructuredRecordActionState.Uncertain)!=true)
                    return Result.Failure(FormActionErrors.StateConflict);
                outcome=run.RequestDeliveryReview(recipientUserId,expectedRevision,decision,actor.Value,now);
            }
            else if(onlyRecipient)
            {
                // Only a confirmed failure that the channel can retry: never an uncertain send nor one that went out.
                var priorOutcome=run.OutcomeJson is null?null:FormDraftPolicy.Read<FormActionOutcomeResponse>(run.OutcomeJson);
                if(priorOutcome?.Recipients?.Any(recipient=>recipient.UserId==recipientUserId&&recipient.Status.State==ArquitecturaBase.Application.Models.StructuredData.StructuredRecordActionState.Failed
                    &&recipient.Status.CanRetry)!=true)return Result.Failure(FormActionErrors.StateConflict);
                outcome=run.RequestRecipientRetry(recipientUserId,expectedRevision,now,actor.Value);
            }
            else
            {
                outcome=retry?run.RequestRetry(now,actor.Value):run.RequestConsult(now,actor.Value);
            }
            if(outcome.IsSuccess&&run.State is FormActionRunState.Waiting or FormActionRunState.Running)runs.AddPendingNotice();
            return outcome;
        },CommitPolicy.OnSuccess,cancellationToken);
        return changed.IsFailure?changed.Error:await GetAsync(recordId,cancellationToken);
    }
}
