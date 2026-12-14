using System.Globalization;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;
internal sealed class FormDraftService(IFormDraftRepository repository, FormDefinitionReadPolicy reads, IUnitOfWork unitOfWork,
    IRequestValidator validator, FormDraftAccessGuard accessGuard, IFormChangeProtector protector,
    TimeProvider timeProvider, ILogger<FormDraftService> logger) : IFormDraftService
{
    public Task<Result<FormDraftCommitResponse>> CreateAsync(SaveFormDraftRequest request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<FormDraftCommitResponse>>(logger, "CreateFormDraft", async () =>
    {
        var access = await CheckCreatorAsync(request, cancellationToken); if (access.IsFailure) return access.Error;
        request = request with { Name = FormDraftPolicy.NormalizeName(request.Name)!, Prefix = request.Prefix?.Trim().ToUpperInvariant()! };
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        if (request.ExpectedRevision.HasValue) return FieldErrors.On(FormDefinitionErrors.ContentInvalid, "expectedRevision");
        if (FormChannelModePolicy.Converses(request.Draft.ChannelModes) && !reads.ConversationOffered)
            return FieldErrors.On(FormConversationErrors.Unavailable, "draft.channelModes");
        request = FormDraftPolicy.Normalize(request);
        return await unitOfWork.ExecuteInTransactionAsync(ct => SaveAsync(null, request, access.Value, ct), CommitPolicy.OnSuccess, cancellationToken);
    });
    public Task<Result<FormDraftCommitResponse>> UpdateAsync(Guid id, SaveFormDraftRequest request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<FormDraftCommitResponse>>(logger, "UpdateFormDraft", async () =>
    {
        var access = await accessGuard.CheckAsync(true, cancellationToken); if (access.IsFailure) return access.Error;
        request = request with { Name = FormDraftPolicy.NormalizeName(request.Name)!, Prefix = request.Prefix?.Trim().ToUpperInvariant()! };
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        if (!request.ExpectedRevision.HasValue) return FieldErrors.On(FormDefinitionErrors.ContentInvalid, "expectedRevision");
        if (FormChannelModePolicy.Converses(request.Draft.ChannelModes) && !reads.ConversationOffered)
            return FieldErrors.On(FormConversationErrors.Unavailable, "draft.channelModes");
        request = FormDraftPolicy.Normalize(request, supplyMissingSubmitLabel: false);
        return await unitOfWork.ExecuteInTransactionAsync(ct => SaveAsync(id, request, access.Value, ct), CommitPolicy.OnSuccess, cancellationToken);
    });
    // The creation from a proposal names whose it is, also a channel's person without a web session; the rest is the session's.
    private Task<Result<Guid>> CheckCreatorAsync(SaveFormDraftRequest? request, CancellationToken ct) => request?.ActorUserId is { } actor
        ? accessGuard.CheckActorAsync(actor, true, ct) : accessGuard.CheckAsync(true, ct);
    private async Task<Result<FormDraftCommitResponse>> SaveAsync(Guid? id, SaveFormDraftRequest request, Guid actor, CancellationToken ct)
    {
        var kind = id.HasValue ? "Update" : "Create";
        // F21: a copy of a library standard is the same request by its standard, name, prefix and folder: the ids of the catalogs it creates
        // or finds depend on who saved first, so they are not part of what a repeated request must match. The folder joins only when
        // there is one, so a result saved before it did (always without a folder) still matches its repeat.
        var canonicalRequest = FormDraftPolicy.Serialize(request.Standard is { } copied
            ? new { kind, definitionId = id, request = copied.FolderId is { } folderId
                ? (object)new { request.RequestId, request.Name, request.Prefix, standard = new { copied.Key, copied.Version }, folderId }
                : new { request.RequestId, request.Name, request.Prefix, standard = new { copied.Key, copied.Version } } }
            : new { kind, definitionId = id, request = (object)request });
        await repository.LockRequestAsync(actor, request.RequestId, ct);
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var previous = await repository.GetChangeAsync(actor, request.RequestId, ct);
        if (previous is not null)
        {
            if (previous.Kind != kind || (id.HasValue && previous.DefinitionId != id.Value)) return FormDefinitionErrors.RequestConflict;
            if (nowUtc >= previous.ResultExpiresAtUtc || previous.ProtectedResult is null) return FormDefinitionErrors.ChangeExpired;
            var stored = protector.Unprotect(Context(previous), previous.ProtectedResult);
            return protector.Matches(stored, canonicalRequest) ? stored.Result : FormDefinitionErrors.RequestConflict;
        }
        var identity = id.HasValue ? await repository.FindIdentityAsync(id.Value, ct) : null;
        // Only the expected revision proves that its identity will still apply after locking the definition.
        var locksGlobalDefinitions = !id.HasValue
            || (identity is not null
                && (identity.Revision != request.ExpectedRevision
                    || !string.Equals(identity.Prefix, request.Prefix, StringComparison.Ordinal)
                    || !FormDraftPolicy.SameNames(identity.NameJson, request.Name)));
        if (locksGlobalDefinitions) await repository.LockDefinitionsAsync(ct);
        if (id.HasValue) await repository.LockDefinitionAsync(id.Value, ct);
        var definition = id.HasValue ? await repository.GetAsync(id.Value, ct) : null;
        if (id.HasValue && definition is null) return FormDefinitionErrors.NotFound;
        if (definition is not null && definition.Revision != request.ExpectedRevision) return FormDraftErrors.RevisionConflict;
        if (definition is { PrefixLocked: true } && definition.Prefix != request.Prefix) return FormDefinitionErrors.PrefixLocked;
        var inputFieldIds = request.Draft.Fields.Select(field => field.FieldId ?? field.ReplacesFieldId)
            .Where(id => id.HasValue).Select(id => id!.Value).Distinct().ToArray();
        var inputChoiceIds = request.Draft.Fields.SelectMany(field => field.Options ?? [])
            .Where(option => option.ChoiceId.HasValue).Select(option => option.ChoiceId!.Value).Distinct().ToArray();
        var retiredIdentities = definition is null ? FormRetiredIdentities.Empty
            : await repository.FindRetiredIdentitiesAsync(definition.Id, inputFieldIds, inputChoiceIds, ct);
        var resolved = FormDraftPolicy.Resolve(request, definition, retiredIdentities); if (resolved.IsFailure) return resolved.Error;
        // BI1-A: a form added from the library keeps what its standard needs in the bound questions.
        if (definition?.StandardBindingsJson is { } bindings)
        {
            var bound = FormStandardPolicy.CheckBound(bindings, FormDraftPolicy.Read<FormQuestionSchema>(definition.SchemaJson).Fields, resolved.Value.Draft.Fields);
            if (bound.IsFailure) return bound.Error;
        }
        // IV1-A and IV2-A: only a bound question has the toggles and the starting option its standard declares, also in the copy being added.
        var boundIds = definition?.StandardBindingsJson is { } sealedBindings ? FormDraftPolicy.Read<Dictionary<string, Guid>>(sealedBindings).Values.ToArray()
            : definition is null && request.Standard is { } origin ? FormStandardPolicy.Bindings(origin, resolved.Value.IdentityMap).Values.ToArray() : [];
        var declared = FormStandardPolicy.CheckDeclared(boundIds, resolved.Value.Draft.Fields); if (declared.IsFailure) return declared.Error;
        var creating = definition is null;
        if (creating)
        {
            definition = BusinessFormDefinition.Create();
            await repository.LockDefinitionAsync(definition.Id, ct);
        }
        if ((creating || !string.Equals(definition!.Prefix, request.Prefix, StringComparison.Ordinal))
            && await repository.ExistsPrefixAsync(request.Prefix, definition!.Id, ct))
            return FieldErrors.On(FormDefinitionErrors.PrefixTaken, "prefix");
        var draft = resolved.Value.Draft;
        // Source locks also protect creation and renaming now that catalog deletion no longer takes the global lock.
        var sources = draft.Fields.Select(field => field.Source).OfType<FormQuestionSource>().ToArray();
        var catalogIds = sources.Select(source => source.Catalog).OfType<Guid>().Distinct().ToArray();
        var matches = sources.SelectMany(source => source.Match ?? []).ToArray();
        var fixedItemIds = matches.Select(match => Guid.TryParse(match.Value, out var id) ? (Guid?)id : null)
            .OfType<Guid>().Distinct().ToArray();
        var usesPersonAttributes = matches.Any(match => match.PersonAttributeId.HasValue);
        if (catalogIds.Length > 0 || fixedItemIds.Length > 0 || usesPersonAttributes)
            await repository.LockDraftSourcesAsync(catalogIds, fixedItemIds, usesPersonAttributes, ct);
        var updated = definition!.SetDraft(request.ExpectedRevision ?? 1, request.Name[draft.Culture], FormDraftPolicy.Serialize(request.Name), request.Prefix, draft.Culture,
            FormDraftPolicy.Serialize(draft.SubmitLabel), FormDraftPolicy.Serialize(new FormQuestionSchema(1, draft.Fields, draft.Sections)), FormDraftPolicy.QuestionCount(draft.Fields), creating, request.OfferWhen,
            draft.AppOnly == true, draft.DocumentReading is { } reading ? FormDraftPolicy.Serialize(reading) : null,
            FormChannelModePolicy.Parse(draft.ChannelModes));
        if (updated.IsFailure) return updated.Error;
        if (creating && request.Standard is { } standard)
        {
            definition.RecordStandard(standard.Key, standard.Version, FormDraftPolicy.Serialize(FormStandardPolicy.Bindings(standard, resolved.Value.IdentityMap)));
            // The catalogs, rules and folder of the copy go in this same save (the deferred key, backend.md).
            if (standard.RecordAsync is { } record && await record(definition, resolved.Value.IdentityMap, ct) is { IsFailure: true } recorded) return recorded.Error;
        }
        var change = BusinessFormDraftChange.Create(actor, request.RequestId, definition.Id, kind, request.ExpectedRevision, definition.Revision, nowUtc.AddDays(30));
        var response = new FormDraftCommitResponse(request.RequestId, reads.Annotate(FormDraftPolicy.Definition(definition)), resolved.Value.IdentityMap,
            new(change.ResultExpiresAtUtc));
        var protectedResult = protector.Protect(Context(change), canonicalRequest, response);
        if (protectedResult.Length > 1048576) return FieldErrors.On(FormDefinitionErrors.ResultTooLarge, "draft");
        change.SetProtectedResult(protectedResult);
        if (creating && request.Proposal is { } proposal) definition.RecordProposal(proposal.ProposalId, proposal.EvidenceJson);
        if (creating && request.Proposal?.RecordAsync is { } recordProposal && await recordProposal(definition, ct) is { IsFailure: true } proposed) return proposed.Error;
        if (creating) repository.Add(definition);
        repository.AddRetiredIdentities(definition.Id, resolved.Value.NewlyRetiredIdentities);
        repository.AddChange(change);
        await repository.UpdateExpiredResultsAsync(nowUtc, ct, locksGlobalDefinitions ? null : definition.Id);
        return response;
    }
    public Task<Result<FormDefinitionDetailResponse>> GetAsync(Guid id, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<FormDefinitionDetailResponse>>(logger, "GetFormDefinition", async () =>
    {
        var access = await accessGuard.CheckAsync(false, cancellationToken); if (access.IsFailure) return access.Error;
        return await reads.FindAsync(id, access.Value, cancellationToken);
    });
    public Task<Result<FormRecoveredChangeResponse>> GetChangeAsync(Guid requestId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<FormRecoveredChangeResponse>>(logger, "GetFormDraftChange", async () =>
    {
        var access = await accessGuard.CheckAsync(false, cancellationToken); if (access.IsFailure) return access.Error;
        var change = await reads.FindChangeAsync(access.Value, requestId, cancellationToken);
        if (change is null) return FormDefinitionErrors.ChangeNotFound;
        if (timeProvider.GetUtcNow().UtcDateTime >= change.ResultExpiresAtUtc || change.ProtectedResult is null) return FormDefinitionErrors.ChangeExpired;
        var result = protector.Unprotect(change.Context, change.ProtectedResult).Result;
        return new FormRecoveredChangeResponse(requestId, change.Context.Kind, "Committed", change.CommittedAtUtc, change.CurrentRevision, result);
    });
    public Task<Result<FormDefinitionsPageResponse>> ListAsync(ListFormDefinitionsRequest request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<FormDefinitionsPageResponse>>(logger, "ListFormDefinitions", async () =>
    {
        var access = await accessGuard.CheckAsync(false, cancellationToken); if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        return await reads.ListAsync(request with { DisplayCulture = DisplayCulture() }, access.Value, cancellationToken);
    });
    public Task<Result<FormDefinitionFacetsResponse>> GetFacetsAsync(ListFormDefinitionsRequest request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<FormDefinitionFacetsResponse>>(logger, "GetFormDefinitionFacets", async () =>
    {
        var access = await accessGuard.CheckAsync(false, cancellationToken); if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        var counts = await reads.CountFacetsAsync(request with { DisplayCulture = DisplayCulture() }, cancellationToken); return new FormDefinitionFacetsResponse(counts.Active, counts.Published, counts.Drafts, counts.Deactivated);
    });
    private static string DisplayCulture() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";
    private static FormChangeProtectionContext Context(BusinessFormDraftChange change) => new(change.Id, change.OperatorUserId,
        change.RequestId, change.DefinitionId, change.Kind, change.ResultFormat);
}
