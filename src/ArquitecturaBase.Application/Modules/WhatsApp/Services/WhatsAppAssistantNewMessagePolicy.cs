using System.Text.Json;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantNewMessagePolicy(IWhatsAppAssistantReader reader, IWhatsAppAssistantRepository requests,
    WhatsAppAssistantAutomaticPolicy automatic, WhatsAppAssistantReplyPolicy replies, WhatsAppConversationalLoadOpeningPolicy loads,
    WhatsAppAssistantTurnContextPolicy contexts, TimeProvider clock)
{
    public async Task<(WhatsAppAssistantRequest? Request, string? Typing)> PrepareAsync(WhatsAppContact contact,
        WhatsAppAssistantSourceRow? source, CancellationToken ct)
    {
        if (source is null || source.AssistantProcessedAtUtc is not null || source.State == WhatsAppAssistantSourceState.Waiting
            || await requests.GetBySourceAsync(contact.Id, source.Id, WhatsAppAssistantRequestKind.Automatic, ct) is not null)
            return default;
        if (await replies.WaitsForBurstAsync(contact.Id, source.OccurredAtUtc, ct)) return default;

        var previous = await reader.FindChangeRequestAsync(contact.Id, ct);
        var captured = await contexts.CaptureAsync(contact, source, previous, ct);
        if (captured is null || source.ContentExpiresAtUtc <= clock.GetUtcNow().UtcDateTime)
        {
            await automatic.MarkSourceAsync(source, ct);
            return default;
        }

        var load = await loads.OpenAsync(contact, source, ct);
        var context = await contexts.ForMessageAsync(contact, captured, source, previous, load is not null, ct);
        var row = WhatsAppAssistantRequest.Create(Guid.CreateVersion7(), contact.Id, source.Id, context.ActorUserId,
            context.SubjectUserId!.Value, WhatsAppAssistantRequestKind.Automatic, contact.ModeRevision, contact.LinkRevision,
            JsonSerializer.Serialize(context, JsonSerializerOptions.Web), clock.GetUtcNow().UtcDateTime, source.ContentExpiresAtUtc);
        if (previous is { } change && load is null) row.ContinueFrom(change);
        if (CarriedAttachment(source) is { } attachment) row.CarryAttachment(attachment);
        requests.Add(row);
        var typing = WhatsAppAssistantAccessPolicy.WithSavedAgent(captured) ? source.WaMessageId : null;
        if (load is not null && !await loads.AllowAsync(contact, row, load, source, ct)) return default;
        return (row, typing);
    }

    // An unread attachment is handled by the server and carries nothing for the engine.
    internal static Guid? CarriedAttachment(WhatsAppAssistantSourceRow source) =>
        source.Spreadsheet?.MessageId ?? (source.Document is { ReadingJson.Length: > 0 } document ? document.MessageId : null);
}
