using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, E4: reads the configuration, permission and saved outcome of a conversational load without opening a transaction, keeping
/// <see cref="WhatsAppConversationalLoadReadingPolicy"/> isolated to the capability's allowed read ports.
/// </summary>
internal sealed class WhatsAppConversationalLoadOutcomePolicy(IWhatsAppSettingsReader settings, IWhatsAppAssistantAgentReader agents,
    IStructuredConversationSource? conversationSource = null, IPublicOrigin? publicOrigin = null)
{
    public Task<WhatsAppSettingsResponse> FindSettingsAsync(CancellationToken ct) => settings.FindAsync(ct);

    public async Task<bool> CountInterpretedAsync(WhatsAppConversationalLoad load, CancellationToken ct) =>
        load.CountInterpreted((await agents.FindMainAsync(ct))?.Limits.MaxLoadInterpreted ?? WhatsAppAssistantAgentLimits.DefaultLoadInterpreted);

    public Task<bool> CanCreateAsync(Guid actorUserId, CancellationToken ct) =>
        conversationSource?.CanCreateAsync(actorUserId, ct) ?? Task.FromResult(true);

    public async Task<string?> ViewFormNameAsync(WhatsAppConversationalLoad load, CancellationToken ct) =>
        conversationSource is null ? null
            : (await conversationSource.ViewAsync(new(load.DefinitionId, load.VersionId, load.ActorUserId, load.Culture,
                new Dictionary<string, string>(), new Dictionary<Guid, int>(), WithValues: false), ct))?.Form;

    public async Task<string> FinishedTextAsync(WhatsAppConversationalLoad load, CancellationToken ct)
    {
        if (load.State == WhatsAppConversationalLoadState.Confirmed && load.RecordNumber is { } number)
        {
            var saved = conversationSource is null ? null
                : (await conversationSource.ListSavedAsync([load.ReceiptId], load.Culture, ct)).FirstOrDefault(item => item.SourceReceiptId == load.ReceiptId);
            var presentation = saved is null ? null : new StructuredRecordPresentation(saved.Number, saved.AppPath, saved.State == "PendingApproval");
            return WhatsAppConversationalLoadReplyPolicy.Saved(presentation, number, publicOrigin?.Value, load.Culture);
        }
        if (load.ReasonCode == WhatsAppConversationalLoadService.ConversationUnavailableCode && load.State != WhatsAppConversationalLoadState.Expired)
            return WhatsAppConversationalLoadReplyPolicy.NotSaved(load.ReasonCode, load.Culture);
        var form = await ViewFormNameAsync(load, ct);
        return load.State == WhatsAppConversationalLoadState.Expired
            ? WhatsAppConversationalLoadReplyPolicy.Expired(load.LifetimeHours, load.Culture, form)
            : WhatsAppConversationalLoadReplyPolicy.Cancelled(form, load.Culture);
    }
}
