using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantCapturedTurnPolicy(IWhatsAppAssistantRepository requests, WhatsAppAssistantAccessPolicy access,
    WhatsAppAssistantSuggestionPolicy proposals, WhatsAppAssistantAutomaticPolicy automatic, IWhatsAppAssistantReader reader,
    WhatsAppAssistantOfferCapacityPolicy capacity, TimeProvider clock)
{
    public async Task<Result<WhatsAppAssistantWorkResponse?>> PrepareAsync(WhatsAppContact contact, WhatsAppAssistantSourceRow source,
        Guid recordId, CancellationToken ct)
    {
        if (source.AssistantProcessedAtUtc is not null || await requests.GetByCapturedRecordAsync(contact.Id, recordId, ct) is not null)
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        var culture = await access.CaptureConfiguredCultureAsync(contact, ct);
        if (culture.IsFailure || source.ContentExpiresAtUtc <= clock.GetUtcNow().UtcDateTime)
        {
            await automatic.MarkSourceAsync(source, ct);
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        }
        var configured = await proposals.ListConfiguredAsync(contact.UserId!.Value, culture.Value, recordId, ct);
        if (configured.IsFailure)
        {
            if (configured.Error.Type is ErrorType.Validation or ErrorType.Unauthorized or ErrorType.Forbidden or ErrorType.NotFound or ErrorType.Gone)
                await automatic.MarkSourceAsync(source, ct);
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        }
        await automatic.MarkSourceAsync(source, ct);
        var always = await FirstAlwaysAsync(contact, configured.Value.Candidates, ct);
        if (always is not null && configured.Value.SuggestionSetId is { } setId)
            return await PrepareAlwaysAsync(contact, source, recordId, setId, always.SuggestionId, culture.Value, ct);

        if (contact.Mode == WhatsAppConversationMode.Manual) return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        var context = await access.CaptureAsync(contact, null, ct);
        if (context.IsFailure) return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        var row = CreateAutomatic(contact, source, WhatsAppAssistantAccessPolicy.ForCapturedRecord(context.Value.Context, recordId));
        if (!row.SetCapturedSuggestion(recordId, null, null, culture.Value, false, clock.GetUtcNow().UtcDateTime))
            return WhatsAppAssistantErrors.StateConflict;
        requests.Add(row);
        if (!await AllowNewAutomaticAsync(contact, row, ct)) return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        if (!configured.Value.Candidates.Any(candidate => candidate.Mode == "Assistant"))
        {
            row.FinishWithoutReply(false, clock.GetUtcNow().UtcDateTime);
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        }
        return Result.Success<WhatsAppAssistantWorkResponse?>(WhatsAppAssistantWaitingTurnPolicy.Work(row, source, true));
    }

    private async Task<StructuredFormSuggestionCandidate?> FirstAlwaysAsync(WhatsAppContact contact,
        IReadOnlyList<StructuredFormSuggestionCandidate> candidates, CancellationToken ct)
    {
        foreach (var candidate in candidates.Where(candidate => candidate.Mode == "Always"))
        {
            if (contact.Mode != WhatsAppConversationMode.Manual && (candidate.CreatesAutomaticLoop
                || await reader.ExistsDeclinedAsync(contact.Id, candidate.Form.DefinitionId, ct))) continue;
            return candidate;
        }
        return null;
    }

    private async Task<Result<WhatsAppAssistantWorkResponse?>> PrepareAlwaysAsync(WhatsAppContact contact,
        WhatsAppAssistantSourceRow source, Guid recordId, Guid setId, Guid suggestionId, string culture, CancellationToken ct)
    {
        WhatsAppAssistantRequest row;
        if (contact.Mode == WhatsAppConversationMode.Manual)
            row = WhatsAppAssistantRequest.CreateConfiguredManual(Guid.CreateVersion7(), contact.Id, source.Id, contact.UserId!.Value,
                recordId, setId, suggestionId, culture, contact.ModeRevision, contact.LinkRevision, clock.GetUtcNow().UtcDateTime, source.ContentExpiresAtUtc);
        else
        {
            var captured = await access.CaptureAsync(contact, null, ct);
            if (captured.IsFailure) return Result.Success<WhatsAppAssistantWorkResponse?>(null);
            row = CreateAutomatic(contact, source, WhatsAppAssistantAccessPolicy.ForCapturedRecord(captured.Value.Context, recordId));
            if (!row.SetCapturedSuggestion(recordId, setId, suggestionId, culture, true, clock.GetUtcNow().UtcDateTime))
                return WhatsAppAssistantErrors.StateConflict;
        }
        requests.Add(row);
        if (row.Kind == WhatsAppAssistantRequestKind.Automatic && !await AllowNewAutomaticAsync(contact, row, ct))
            return Result.Success<WhatsAppAssistantWorkResponse?>(null);
        return Result.Success<WhatsAppAssistantWorkResponse?>(WhatsAppAssistantWaitingTurnPolicy.Work(row, source, false));
    }

    private async Task<bool> AllowNewAutomaticAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, CancellationToken ct)
    {
        var context = WhatsAppAssistantSuggestionPolicy.Context(WhatsAppAssistantSuggestionPolicy.Reference(row));
        if (await capacity.HasOfferCapacityAsync(contact.Id, context, ct)) return true;
        row.FinishWithoutReply(true, clock.GetUtcNow().UtcDateTime);
        return false;
    }

    private WhatsAppAssistantRequest CreateAutomatic(WhatsAppContact contact, WhatsAppAssistantSourceRow source, AssistantChannelContext context) =>
        WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), contact.Id, source.Id, context.ActorUserId, context.SubjectUserId!.Value,
            WhatsAppAssistantRequestKind.Automatic, contact.ModeRevision, contact.LinkRevision, JsonSerializer.Serialize(context, JsonSerializerOptions.Web),
            clock.GetUtcNow().UtcDateTime, source.ContentExpiresAtUtc);
}
