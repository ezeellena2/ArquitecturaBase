using System.Globalization;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppChatLoadService(WhatsAppChatRecordsPolicy records, ICurrentUser currentUser,
    ILogger<WhatsAppChatLoadService> logger) : IWhatsAppChatLoadService
{
    public Task<Result<WhatsAppChatLoadDetailResponse>> GetAsync(Guid contactId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<WhatsAppChatLoadDetailResponse>>(logger, "GetWhatsAppChatLoadQuery", async () =>
        {
            if (currentUser.UserId is not { } actor) return WhatsAppChatErrors.SessionRequired;
            var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";
            if (await records.FindLoadAsync(contactId, culture, withValues: true, cancellationToken) is not { } found) return WhatsAppConversationalLoadErrors.NotFound;
            // Asked after reading the values: a permission revoked meanwhile returns none.
            var canRead = (await records.ReadAsync(actor, culture, [], cancellationToken)).CanReadRecords;
            var (load, view) = found;
            return new WhatsAppChatLoadDetailResponse(load.LoadId, load.Revision, load.State.ToString(), view.Form, load.CreatedAtUtc,
                WhatsAppChatRecordsPolicy.ExpiresAt(load), load.Uncertain, canRead, canRead ? WhatsAppChatRecordsPolicy.Questions(load, view) : null);
        });
}
