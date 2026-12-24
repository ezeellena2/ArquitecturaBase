using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Time.Testing;
namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
internal sealed class FormActionFixture : IFormPdfDesignReader
{
    public FormRuleFixture Rules { get; }
    public FormPdfDesignStoredRow? CurrentDesign { get; set; }
    public MemoryFormActionRuns Runs { get; }=new();
    public MemoryFormActionRecipients Recipients { get; }=new();
    public FakeFormPdfActionService Pdf { get; }=new();
    public FakeTimeProvider Clock { get; }=new(new DateTimeOffset(2026,10,16,12,0,0,TimeSpan.Zero));
    public FormVersionSchema Schema { get; }
    public FormActionRunRecorder Recorder { get; }
    public FakeFormActionChannel Channel { get; }=new();
    public FormActionFixture(string originalCulture = "es")
    {
        Rules = new(originalCulture);
        Schema=new(1,[new(Rules.FieldId,"visit","longText",new Dictionary<string,string>{{"es","Visita"},{"en","Visit"}},null,false,10000,null)]);
        Recorder=new(Rules,Runs,Recipients,Pdf,new(Rules,this),[Channel],Clock);
    }
    public (BusinessFormRecord Record,FormActionRecordRow Snapshot) Capture(IReadOnlyList<FormRule> rules,string answer="Answer", string? presentationCulture = null, bool enteredInApp = false)
    {
        var ruleSet=BusinessFormRuleSet.Create(Rules.Definition.Id,1,Rules.Definition.Culture,FormDraftPolicy.Serialize(rules),rules.SelectMany(rule=>rule.Actions).Any(action=>action.Kind=="RequestApproval"),FormDraftPolicy.Serialize(Schema));
        Rules.RuleSets.Add(ruleSet);Rules.Definition.SetActiveRuleSetId(ruleSet.Id);
        var values=FormDraftPolicy.Serialize(new[]{new{fieldId=Rules.FieldId,value=answer}});
        var record=BusinessFormRecord.Create(Rules.Definition.Id,Guid.NewGuid(),1,Rules.User.UserId!.Value,Guid.NewGuid(),Clock.GetUtcNow().UtcDateTime,values,ruleSet.Id,presentationCulture,enteredInApp);
        Runs.Records.Add(record);Recipients.People[record.ActorUserId]=new(record.ActorUserId,"en","Author");
        var stored=new FormRecordStoredRow(record.SourceReceiptId,record.Id,1,record.DefinitionId,"VIS",record.VersionId,1,
            "{\"es\":\"Visitas\",\"en\":\"Visits\"}",FormDraftPolicy.Serialize(Schema),values);
        return(record,new(new(stored,record.SubmittedAtUtc,new(record.ActorUserId,"Author")),Rules.Definition.Culture));
    }
    public static FormRuleAction Action(string kind="NotifyAuthor",bool includePdf=false)=>new(Guid.NewGuid(),kind,null,kind is "NotifyAuthor" or "NotifyRole"
        ?new Dictionary<string,string>{{"es","Recibimos {número}: {Visita}"},{"en","Received {number}: {Visit}"}}:null,includePdf);
    public Task<FormPdfDesignStoredRow?> FindCurrentAsync(Guid definitionId, CancellationToken ct) =>
        Task.FromResult(CurrentDesign?.DefinitionId == definitionId ? CurrentDesign : null);
    public Task<FormRuleDefinitionRow?> FindDefinitionAsync(Guid definitionId, CancellationToken ct) => throw new NotSupportedException();
    public Task<FormPdfDesignStoredRow?> FindRevisionAsync(Guid definitionId, long revision, CancellationToken ct) => throw new NotSupportedException();
    public Task<FormPdfDocumentRow?> FindDocumentAsync(Guid recordId, Guid documentId, CancellationToken ct) => throw new NotSupportedException();
}
internal sealed class MemoryFormActionRuns:IFormActionRunRepository,IFormActionRunReader
{
    public Task<FormIssueConfirmationResponse?> FindIssueConfirmationAsync(Guid recordId,Guid actorUserId,CancellationToken cancellationToken)=>
        Task.FromResult<FormIssueConfirmationResponse?>(Runs.FirstOrDefault(run=>run.RecordId==recordId&&run.Kind=="IssueDocument"&&run.State==FormActionRunState.Uncertain
            &&run.FailureCode==FormActionErrors.AwaitingConfirmation.Code&&Records.Any(record=>record.Id==recordId&&record.ActorUserId==actorUserId&&record.CanBeAmended)) is {} run
            ?new(run.Id,null,null,null):null);
    public List<BusinessFormActionRun> Runs { get; }=[];public List<BusinessFormTask> Tasks { get; }=[];public List<BusinessFormRecord> Records { get; }=[];
    public Action? BeforeWorkflowReturn { get; set; }
    public Task<Guid?> FindDefinitionIdAsync(Guid id,CancellationToken ct)=>Task.FromResult(Runs.SingleOrDefault(run=>run.Id==id)?.DefinitionId);
    public Task<BusinessFormRecord?> GetRecordAsync(Guid id,CancellationToken ct)=>Task.FromResult(Records.SingleOrDefault(record=>record.Id==id));
    public List<Guid> DocumentReviewers { get; }=[];
    public Task<IReadOnlyList<Guid>> ListValueSettersAsync(BusinessFormRecord record,CancellationToken ct)=>Task.FromResult<IReadOnlyList<Guid>>(
        [..Records.Append(record).Where(version=>version.DefinitionId==record.DefinitionId&&version.Number==record.Number).Select(version=>version.CorrectedByUserId).OfType<Guid>(),..DocumentReviewers]);
    public Task<BusinessFormActionRun?> GetAsync(Guid id,CancellationToken ct)=>Task.FromResult(Runs.SingleOrDefault(run=>run.Id==id));
    public Task<IReadOnlyList<BusinessFormActionRun>> ListForEventAsync(Guid recordId,string eventName,CancellationToken ct)=>Task.FromResult<IReadOnlyList<BusinessFormActionRun>>(Runs.Where(run=>run.RecordId==recordId&&run.Event==eventName).ToArray());
    public Task<IReadOnlyList<BusinessFormActionRun>> ListLiveIssuancesAsync(Guid recordId,CancellationToken ct)=>Task.FromResult<IReadOnlyList<BusinessFormActionRun>>(Runs.Where(run=>run.RecordId==recordId&&run.IsLiveIssuance).ToArray());
    public Task<BusinessFormTask?> GetOpenTaskAsync(Guid id,CancellationToken ct)=>Task.FromResult(Tasks.SingleOrDefault(task=>task.RecordId==id&&task.State==FormTaskState.Open));
    public int PendingNotices { get; private set; }
    public DateTime? NextDueAtUtc { get; set; }
    public void Add(BusinessFormActionRun run)=>Runs.Add(run);public void AddTask(BusinessFormTask task)=>Tasks.Add(task);
    public void AddPendingNotice()=>PendingNotices++;
    public Task<IReadOnlyList<Guid>> ListExistingPdfRunIdsAsync(IReadOnlyList<Guid> ids,CancellationToken ct)=>Task.FromResult<IReadOnlyList<Guid>>(
        Runs.Where(run=>ids.Contains(run.Id)&&run.Kind=="GeneratePdf"&&Records.Any(record=>record.Id==run.RecordId)).Select(run=>run.Id).ToArray());
    public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc,CancellationToken ct)=>Task.FromResult<IReadOnlyList<Guid>>(Runs.Select(run=>run.Id).ToArray());
    public Task<DateTime?> FindNextDueAtAsync(DateTime nowUtc,CancellationToken ct)=>Task.FromResult(NextDueAtUtc);
    public Task<FormWorkflowResponse?> FindWorkflowAsync(Guid id,CancellationToken ct)
    {
        BeforeWorkflowReturn?.Invoke();var record=Records.SingleOrDefault(record=>record.Id==id);
        return Task.FromResult(record is null?null:new FormWorkflowResponse(id,record.State.ToString(),1,null,
            Runs.Where(run=>run.RecordId==id).Select(run=>new FormActionRunResponse(run.Id,run.RuleId,run.Kind,run.Event,run.Order,run.State.ToString(),run.FailureCode,null,
                run.State==FormActionRunState.Uncertain,run.State==FormActionRunState.Failed&&run.CanRetry,run.AcceptedAtUtc,run.UpdatedAtUtc,run.CompletedAtUtc,
                run.Fence,(run.OutcomeJson is null?[]:FormDraftPolicy.Read<FormActionOutcomeResponse>(run.OutcomeJson).Recipients??[]).Select(recipient=>new FormActionRecipientResponse(new(recipient.UserId,recipient.DisplayName),recipient.ChannelId,recipient.Status.State.ToString(),recipient.Status.FailureCode,null,
                    run.State==FormActionRunState.Uncertain&&recipient.Status.State==ArquitecturaBase.Application.Models.StructuredData.StructuredRecordActionState.Uncertain,
                    recipient.Status.State==ArquitecturaBase.Application.Models.StructuredData.StructuredRecordActionState.Failed&&recipient.Status.CanRetry,recipient.Status.Receipt?.DeliveredAtUtc,recipient.Status.Receipt?.ReadAtUtc,
                    run.DeliveryReviewRecipientUserId==recipient.UserId&&run.DeliveryReviewWasSent is {} decision?new(decision,run.DeliveryReviewedAtUtc!.Value,new(run.DeliveryReviewedByUserId!.Value,null)):
                    recipient.Status.Review is {} review?new(review.WasSent,review.ReviewedAtUtc,new(review.ReviewedByUserId,null)):null)).ToArray())).ToArray(),[]));
    }
}
internal sealed class MemoryFormActionRecipients:IFormActionRecipientReader
{
    public Dictionary<Guid,FormActionRecipientRow> People { get; }=[];
    public Task<FormActionRecipientRow?> FindAsync(Guid id,CancellationToken ct)=>Task.FromResult(People.GetValueOrDefault(id));
    public Task<IReadOnlyList<FormActionRecipientRow>> ListForRoleAsync(Guid roleId,CancellationToken ct)=>Task.FromResult<IReadOnlyList<FormActionRecipientRow>>(People.Values.ToArray());
}
internal sealed class FakeFormPdfActionService:IFormPdfActionService
{
    public int Prepared { get; private set; }
    public IReadOnlyList<string> Cultures { get; set; }=["es","en"];
    public List<bool> Executed { get; }=[];public Queue<FormPdfActionOutcomeResponse> Outcomes { get; }=[];
    public Task<Result<FormPdfActionSnapshotResponse>> PrepareAsync(Guid runId,FormActionRecordRow record,CancellationToken ct)
    {
        Prepared++;return Task.FromResult(Result.Success(new FormPdfActionSnapshotResponse(runId,null,0,new(new Dictionary<string,string>{{"es","PDF"},{"en","PDF"}},[],true,null,true),Cultures,"Arquitectura Base",record.Response.Actor,record.Decision)));
    }
    public Task<Result<FormPdfActionOutcomeResponse>> ExecuteAsync(Guid recordId,FormPdfActionSnapshotResponse snapshot,bool reconcile,CancellationToken ct)
    {
        Executed.Add(reconcile);return Task.FromResult(Result.Success(Outcomes.Count>0?Outcomes.Dequeue():new FormPdfActionOutcomeResponse(FormPdfActionState.Completed,[])));
    }
}
