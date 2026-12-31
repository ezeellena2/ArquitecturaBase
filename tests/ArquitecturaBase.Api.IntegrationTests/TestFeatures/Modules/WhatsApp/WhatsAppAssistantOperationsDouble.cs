using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.SystemQueries;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

// Only routes a controlled operation through the real WhatsApp owner. It does not qualify a model or BusinessForms.
internal sealed class WhatsAppAssistantOperationsDouble : IAssistantOperations
{
    private readonly Dictionary<Guid, AssistantOperationResponse> _responses = [];
    public List<AssistantChannelContext> ReadContexts { get; } = [];
    public List<Guid> ReadRequestIds { get; } = [];
    public List<string> Calls { get; } = [];
    public List<AssistantOperationRequest> SubmitRequests { get; } = [];
    public string AvailabilityState { get; set; } = "available";
    /// <summary>Whether the installation reads a PDF or a photo, as Home publishes it; a received document asks it.</summary>
    public bool ReadsDocuments { get; set; } = true;
    public bool AllowSubmit { get; set; }
    public Error? SubmissionFailure { get; set; }
    public Guid? UnavailableRequestId { get; set; }
    public Task<AssistantAvailabilityResponse> GetAvailabilityAsync(CancellationToken ct) =>
        Task.FromResult(new AssistantAvailabilityResponse(AvailabilityState) { ReadsDocuments = ReadsDocuments });
    public Task<Result<AssistantOperationAcceptedResponse>> SubmitAsync(AssistantOperationRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!AllowSubmit) throw new InvalidOperationException("The HTTP scenario advances the real dispatcher explicitly; it never submits a provider operation.");
        Calls.Add("Submit"); SubmitRequests.Add(request);
        return Task.FromResult(SubmissionFailure is {} error ? Result.Failure<AssistantOperationAcceptedResponse>(error)
            : Result.Success(new AssistantOperationAcceptedResponse(request.RequestId, "pending")));
    }
    public Task<Result> CancelAsync(AssistantChannelContext context, Guid requestId, CancellationToken ct) => Task.FromResult(Result.Success());
    public Func<Guid, Task>? BeforeGetReturnsAsync { get; set; }
    public async Task<Result<AssistantOperationResponse>> GetAsync(AssistantChannelContext context, Guid requestId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); Calls.Add("Get"); ReadContexts.Add(context); ReadRequestIds.Add(requestId);
        if (BeforeGetReturnsAsync is { } barrier) await barrier(requestId);
        if (UnavailableRequestId == requestId) return SystemQueryErrors.NotFound;
        if (_responses.TryGetValue(requestId, out var completed)) return completed;
        return SubmitRequests.Any(request=>request.RequestId==requestId)
            ? Result.Success(new AssistantOperationResponse(requestId, "pending", null, null, null))
            : Result.Failure<AssistantOperationResponse>(SystemQueryErrors.NotFound);
    }
    public void Complete(AssistantOperationResponse response) => _responses[response.RequestId] = response;
}

internal sealed record WhatsAppAssistantTestPayload : AssistantCapabilityPayload;

// A neutral owner snapshot is intentional: module integration tests remain removable without BusinessForms.
internal sealed class WhatsAppAssistantFormSource : IStructuredFormSource
{
    private readonly Dictionary<Guid, (Guid Recipient, AssistantObservedProposal Proposal)> _proposals = [];
    public Guid FieldId { get; } = Guid.NewGuid();
    public Guid AlternativeFieldId { get; } = Guid.NewGuid();
    public Guid SuggestionSetId { get; } = Guid.NewGuid();
    public Guid SuggestionId { get; } = Guid.NewGuid();
    public string? SuggestionMode { get; set; }
    public bool SuggestionCreatesLoop { get; set; }
    public List<StructuredFormSuggestionPreparationRequest> SuggestionPreparations { get; } = [];
    public Func<Guid, CancellationToken, Task<bool>>? CanReadAsync { get; set; }
    public Func<Guid, Guid, CancellationToken, Task<bool>>? CanUseCapturedSourceAsync { get; set; }
    public bool IsPublished { get; set; } = true;
    public bool ValuesAvailableForSending { get; set; } = true;
    public Func<Guid, CancellationToken, Task<bool>>? CanCompleteAsync { get; set; }
    public StructuredFormSelectionRow Form { get; } = new(Guid.NewGuid(), Guid.NewGuid(), 1, "VISIT",
        new Dictionary<string,string> { ["es"] = "Registrar visita", ["en"] = "Register visit" }, 1,
        new Dictionary<string,string> { ["es"] = "Enviar", ["en"] = "Submit" }) { DefinitionRevision = 1 };
    public StructuredFormSelectionRow AlternativeForm { get; } = new(Guid.NewGuid(), Guid.NewGuid(), 1, "MAINT",
        new Dictionary<string,string> { ["es"] = "Registrar mantenimiento", ["en"] = "Register maintenance" }, 1,
        new Dictionary<string,string> { ["es"] = "Enviar", ["en"] = "Submit" }) { DefinitionRevision = 1 };
    /// <summary>W1-A: the form also asks where the person is, required unless optional; its send asks for the location first.</summary>
    public bool WithLocation { get; set; }
    public bool LocationOptional { get; set; }
    public Guid LocationFieldId { get; } = Guid.NewGuid();
    /// <summary>W3: the form also has text questions that receive the location and the contact the person shares on their own.</summary>
    public bool SharedQuestions { get; set; }
    public Guid AddressFieldId { get; } = Guid.NewGuid();
    public Guid ReceiverFieldId { get; } = Guid.NewGuid();
    /// <summary>O49: the form also asks for an optional photo, so a reply Meta could not download may be its reply.</summary>
    public bool FileQuestion { get; set; }
    public Guid PhotoFieldId { get; } = Guid.NewGuid();
    public StructuredFormCheckRequest Snapshot => SnapshotFor(Form);
    public StructuredFormCheckRequest SnapshotFor(StructuredFormSelectionRow form) => new(1, "es", form.Name, form.SubmitLabel,
        [new(form.DefinitionId == AlternativeForm.DefinitionId ? AlternativeFieldId : FieldId, "field_" + (form.DefinitionId == AlternativeForm.DefinitionId ? AlternativeFieldId : FieldId).ToString("N"), "shortText", new Dictionary<string,string> { ["es"] = "Lugar", ["en"] = "Place" }, null, false, 80, null, null),
            .. WithLocation && form.DefinitionId == Form.DefinitionId
                ? [new(LocationFieldId, "field_" + LocationFieldId.ToString("N"), "location", new Dictionary<string,string> { ["es"] = "Dónde estás", ["en"] = "Where you are" }, null, !LocationOptional, null, null, null)]
                : Array.Empty<StructuredFormQuestion>(),
            .. SharedQuestions && form.DefinitionId == Form.DefinitionId
                ? [new(AddressFieldId, "field_" + AddressFieldId.ToString("N"), "shortText", new Dictionary<string,string> { ["es"] = "Dirección de entrega", ["en"] = "Delivery address" }, null, false, 120, null, Receives: "location"),
                    new StructuredFormQuestion(ReceiverFieldId, "field_" + ReceiverFieldId.ToString("N"), "shortText", new Dictionary<string,string> { ["es"] = "Recibió", ["en"] = "Received by" }, null, false, 60, null, Receives: "contactName")]
                : Array.Empty<StructuredFormQuestion>(),
            .. FileQuestion && form.DefinitionId == Form.DefinitionId
                ? [new StructuredFormQuestion(PhotoFieldId, "field_" + PhotoFieldId.ToString("N"), "photo", new Dictionary<string,string> { ["es"] = "Foto del lugar", ["en"] = "Photo of the place" }, null, false, null, null, Files: new(0, 1, "cameraOrGallery"))]
                : Array.Empty<StructuredFormQuestion>()], ["es", "en"]);
    public AssistantObservedProposal Proposal(Guid recipient) => ObservedProposal(recipient, "forms.propose-registration", AssistantCapabilityRole.Registration);
    public AssistantObservedProposal ClarificationProposal(Guid recipient) => ObservedProposal(recipient, "forms.clarify-registration", AssistantCapabilityRole.Clarification);
    public AssistantObservedProposal SuggestionProposal(Guid recipient) => ObservedProposal(recipient, "forms.propose-suggestion", AssistantCapabilityRole.Suggestion);
    private AssistantObservedProposal ObservedProposal(Guid recipient, string capability, AssistantCapabilityRole role)
    {
        var turn = Guid.NewGuid();
        var read = new AssistantObservedRead(turn, 1, new(capability == "forms.propose-suggestion" ? "forms.suggestion-candidates" : "forms.assistant-candidates", 1), new WhatsAppAssistantTestPayload());
        var proposal = new AssistantObservedProposal(turn, Guid.NewGuid(), new(capability, 1), new WhatsAppAssistantTestPayload(), role) { ObservedReads = [read] };
        _proposals.Add(proposal.Id, (recipient, proposal)); return proposal;
    }
    public async Task<Result<StructuredFormPrefillResponse>> ValidatePrefillAsync(StructuredFormPrefillRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!IsPublished || request.ForSending && !ValuesAvailableForSending
            || CanCompleteAsync is {} canComplete && !await canComplete(request.RecipientUserId, ct)
            || !_proposals.TryGetValue(request.Proposal.Id, out var registered) || registered.Recipient != request.RecipientUserId
            || !ReferenceEquals(registered.Proposal, request.Proposal)) return Result.Failure<StructuredFormPrefillResponse>(SystemQueryErrors.NotFound);
        var field = new StructuredFormPrefillField(FieldId, "field_" + FieldId.ToString("N"), "shortText", "Lugar", "Sucursal Norte", "Sucursal Norte");
        return Result.Success(new StructuredFormPrefillResponse(Form, 1, [field], [], "La persona contó una visita y mencionó el lugar.", "es"));
    }
    public Task<StructuredFormPreparationResponse> PrepareAsync(Guid recipientUserId, string recipientCulture, Guid definitionId, Guid versionId, bool forSending, CancellationToken ct) => Task.FromResult(new StructuredFormPreparationResponse([], []) { Culture = recipientCulture });
    public Task LockSelectionAsync(Guid definitionId, CancellationToken ct) => Task.CompletedTask;
    public Task<StructuredFormSelectionRow?> FindAsync(Guid recipientUserId, string recipientCulture, Guid definitionId, Guid versionId, CancellationToken ct) =>
        Task.FromResult(IsPublished ? Selection(definitionId, versionId) : null);
    public Task<StructuredFormSelectionRow?> FindAcceptedSessionAsync(Guid recipientUserId, string recipientCulture, Guid definitionId, Guid versionId, CancellationToken ct) =>
        Task.FromResult(Selection(definitionId, versionId));
    public Task<bool> HasEligibleAsync(Guid recipientUserId, string recipientCulture, CancellationToken ct) => Task.FromResult(IsPublished);
    public Task<PagedResult<StructuredFormSelectionRow>> ListAsync(Guid recipientUserId, string recipientCulture, ListStructuredFormsRequest request, CancellationToken ct) =>
        Task.FromResult(new PagedResult<StructuredFormSelectionRow>(IsPublished ? [Form, AlternativeForm] : [], request.Page, request.PageSize, IsPublished ? 2 : 0));
    public Task<IReadOnlyList<StructuredAssistantFormRow>> ListOfferableFormsAsync(Guid recipientUserId, string recipientCulture, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<StructuredAssistantFormRow>>([]);
    public Task<IReadOnlyList<StructuredAssistantFormRow>> ListAssistantFormsAsync(string culture, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<StructuredAssistantFormRow>>([]);
    public async Task<Result<StructuredFormSuggestionsResponse>> ListSuggestionsAsync(Guid recipientUserId,string recipientCulture,Guid sourceRecordId,CancellationToken ct)
    {
        if(SuggestionMode is not ("Always" or "Assistant") || !IsPublished
            || CanCompleteAsync is {} canComplete && !await canComplete(recipientUserId,ct)
            || CanUseCapturedSourceAsync is {} canUse && !await canUse(recipientUserId,sourceRecordId,ct)) return SystemQueryErrors.NotFound;
        var destination=SuggestionCreatesLoop ? Form : AlternativeForm;
        var field=MappedField(destination);
        return new StructuredFormSuggestionsResponse(sourceRecordId,SuggestionSetId,1,Form.Name["es"],Form.Prefix+"-000024",
            [new(FieldId,"field_"+FieldId.ToString("N"),"shortText","Lugar","Sucursal Norte")],
            [new(SuggestionId,SuggestionMode,SuggestionMode=="Assistant" ? "Cuando corresponda registrar mantenimiento" : null,destination,1,"es",
                SnapshotFor(destination).Questions,[],[field],SuggestionCreatesLoop)]);
    }
    public async Task<Result<StructuredFormSuggestionPreparationResponse>> PrepareSuggestionAsync(StructuredFormSuggestionPreparationRequest request,CancellationToken ct)
    {
        SuggestionPreparations.Add(request);
        if(request.ActorUserId is {} actor && (CanReadAsync is not {} canRead || !await canRead(actor,ct))) return SystemQueryErrors.Forbidden;
        var listed=await ListSuggestionsAsync(request.RecipientUserId,request.Culture,request.SourceRecordId,ct);
        if(listed.IsFailure || request.SuggestionSetId is {} set && set!=SuggestionSetId || request.SuggestionId is {} suggestion && suggestion!=SuggestionId
            || request.ForSending && (request.SuggestionSetId is null || request.SuggestionId is null || !ValuesAvailableForSending)) return SystemQueryErrors.NotFound;
        if(SuggestionMode=="Always" && request.Proposal is not null) return SystemQueryErrors.NotFound;
        if(SuggestionMode=="Assistant" && (request.Proposal is not {} proposal || proposal.Capability.Id!="forms.propose-suggestion"
            || !_proposals.TryGetValue(proposal.Id,out var registered) || registered.Recipient!=request.RecipientUserId || !ReferenceEquals(registered.Proposal,proposal)))
            return SystemQueryErrors.NotFound;
        var candidate=listed.Value.Candidates[0];var proposed=MappedField(candidate.Form);
        var included=request.IncludedFieldIds is null || request.IncludedFieldIds.Contains(proposed.FieldId);
        var prefill=new StructuredFormPrefillResponse(candidate.Form,1,included ? [proposed] : [],[],"Continuación de la visita confirmada.","es");
        return new StructuredFormSuggestionPreparationResponse(prefill,[proposed],new(request.SourceRecordId,SuggestionId,SuggestionSetId,
            [new("Field",FieldId,proposed.FieldId)]),SuggestionCreatesLoop);
    }
    private StructuredFormPrefillField MappedField(StructuredFormSelectionRow form)
    {
        var field=form.DefinitionId==AlternativeForm.DefinitionId ? AlternativeFieldId : FieldId;
        return new(field,"field_"+field.ToString("N"),"shortText","Lugar","Sucursal Norte","Sucursal Norte");
    }
    public async Task<Result<StructuredFormClarificationResponse>> ValidateClarificationAsync(StructuredFormClarificationRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(!IsPublished || request.ForSending && !ValuesAvailableForSending
            || CanCompleteAsync is {} canComplete && !await canComplete(request.RecipientUserId,ct)
            || !_proposals.TryGetValue(request.Proposal.Id,out var registered) || registered.Recipient!=request.RecipientUserId
            || !ReferenceEquals(registered.Proposal,request.Proposal) || request.Proposal.Capability.Id!="forms.clarify-registration")
            return SystemQueryErrors.NotFound;
        var result=new StructuredFormClarificationResponse("¿Qué formulario querés completar?",
            [new(Form.DefinitionId,Form.VersionId,"Visita",1),new(AlternativeForm.DefinitionId,AlternativeForm.VersionId,"Mantenimiento",1)]);
        if(request.SelectedDefinitionId is not {} selected) return result;
        var form=selected==Form.DefinitionId ? Form : selected==AlternativeForm.DefinitionId ? AlternativeForm : null;
        return form is null ? Result.Failure<StructuredFormClarificationResponse>(SystemQueryErrors.NotFound)
            : Result.Success(result with {SelectedForm=new(form,1,[],[],"Eligió este formulario entre las opciones ofrecidas.","es")});
    }
    private StructuredFormSelectionRow? Selection(Guid definitionId,Guid versionId) =>
        new[] {Form,AlternativeForm}.SingleOrDefault(form=>form.DefinitionId==definitionId && form.VersionId==versionId);
}
