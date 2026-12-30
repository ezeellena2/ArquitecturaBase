using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Turn = ArquitecturaBase.Application.Models.Assistant.AssistantConversationTurn;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantTurnContextPolicy(WhatsAppAssistantAccessPolicy access,
    WhatsAppAssistantTerminalPolicy terminals, WhatsAppAssistantDocumentPolicy documents,
    WhatsAppAssistantCapabilityPolicy capabilities)
{
    public async Task<AssistantChannelContext?> CaptureAsync(WhatsAppContact contact, WhatsAppAssistantSourceRow source,
        Guid? previous, CancellationToken ct)
    {
        // A spreadsheet without a request can answer a question or load its rows. A document can also go alone.
        var interpretable = source.State == WhatsAppAssistantSourceState.Ready
            || source.State == WhatsAppAssistantSourceState.Alone
                && (previous is not null || source.Document is not null || WhatsAppAssistantSpreadsheetPolicy.Loads(source.Spreadsheet));
        var carriesSpreadsheet = source.Spreadsheet is not null
            || previous is { } continued && await terminals.HasSpreadsheetInChainAsync(contact.Id, continued, ct);
        if (!interpretable) return null;
        var captured = await access.CaptureAsync(contact, null, ct, spreadsheet: carriesSpreadsheet);
        return captured.IsSuccess ? captured.Value.Context : null;
    }

    public async Task<AssistantChannelContext> ForMessageAsync(WhatsAppContact contact, AssistantChannelContext context, WhatsAppAssistantSourceRow source,
        Guid? previous, bool loading, CancellationToken ct)
    {
        if (loading) return WhatsAppAssistantCapabilityPolicy.ForConversationalLoad(context);
        var alone = source.State == WhatsAppAssistantSourceState.Alone && previous is null;
        if (source.Document is { } document)
        {
            if (!alone) return capabilities.ForFile(context, Turn.DocumentWithRequest);
            var turn = WhatsAppAssistantAccessPolicy.IsPhotoKey(document.StorageKey) ? Turn.PhotoAlone : Turn.DocumentAlone;
            return capabilities.ForFile(context, turn, await documents.CanLoadAsync(contact.UserId!.Value, ct));
        }
        if (!WhatsAppAssistantSpreadsheetPolicy.Loads(source.Spreadsheet)) return context;
        return capabilities.ForFile(context, alone ? Turn.SpreadsheetAlone : Turn.SpreadsheetWithRequest);
    }
}
