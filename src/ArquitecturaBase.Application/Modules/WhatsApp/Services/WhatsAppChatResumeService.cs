using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppChatResumeService(WhatsAppChatResumePolicy policy, IWhatsAppConversationRepository repository,
    IWhatsAppChatTemplates templates, IRequestValidator validator, ICurrentUser currentUser, IUnitOfWork unitOfWork,
    TimeProvider clock, ILogger<WhatsAppChatResumeService> logger) : IWhatsAppChatResumeService
{
    private Guid Actor => currentUser.UserId ?? throw new InvalidOperationException("Resuming a chat requires an authenticated operator.");

    public async Task<Result<WhatsAppChatTemplatePreviewResponse>> PreviewAsync(Guid contactId, CancellationToken ct)
    {
        if (await policy.CheckPreviewAsync(contactId, Actor, clock.GetUtcNow().UtcDateTime, ct) is { } error) return error;
        var template = await templates.FindResumeAsync(ct);
        return template.IsFailure ? template.Error : new WhatsAppChatTemplatePreviewResponse(template.Value);
    }

    public Task<Result<WhatsAppOutgoingMessageResponse>> SendAsync(ResumeWhatsAppChatRequest request, CancellationToken ct) =>
        OperationLog.RunAsync<Result<WhatsAppOutgoingMessageResponse>>(logger, "ResumeWhatsAppChat", async () =>
        {
            if (await validator.ValidateAsync(request, ct) is { } error) return error;
            var actor = Actor;
            var revision = request.ExpectedTemplateRevision!;
            var existing = await repository.GetByRequestAsync(request.ContactId, actor, request.RequestId, ct);
            if (existing is not null) return Replay(existing, revision);

            var template = await templates.FindResumeAsync(ct);
            if (template.IsFailure) return template.Error;
            if (template.Value.Revision != revision) return WhatsAppTemplateErrors.Changed;
            return await unitOfWork.ExecuteInTransactionAsync<Result<WhatsAppOutgoingMessageResponse>>(async token =>
            {
                var contact = await repository.GetForUpdateAsync(request.ContactId, token);
                if (contact is null) return WhatsAppChatErrors.NotFound;
                var concurrent = await repository.GetByRequestAsync(contact.Id, actor, request.RequestId, token);
                if (concurrent is not null) return Replay(concurrent, revision);
                var now = clock.GetUtcNow().UtcDateTime;
                if (policy.CheckLockedContact(contact, now) is { } unavailable) return unavailable;
                if (await repository.ExistsUnresolvedOutgoingAsync(contact.Id, token)) return WhatsAppChatErrors.SendPending;
                var outgoing = WhatsAppOutgoingMessage.CreateResumeTemplate(actor, contact.Id, request.RequestId, contact.WaId!,
                    template.Value.Body, revision, template.Value.ButtonText, now);
                repository.Add(outgoing);
                return ToResponse(outgoing);
            }, CommitPolicy.OnSuccess, ct);
        });

    private static Result<WhatsAppOutgoingMessageResponse> Replay(WhatsAppOutgoingMessage outgoing, string revision) =>
        outgoing.Kind == WhatsAppOutgoingMessageKind.ResumeTemplate
        && outgoing.QuickReplies is [var reply] && reply.Id == WhatsAppResumeTemplateReply.Id(revision)
            ? ToResponse(outgoing) : WhatsAppChatErrors.RequestConflict;

    private static WhatsAppOutgoingMessageResponse ToResponse(WhatsAppOutgoingMessage outgoing) =>
        new(outgoing.Id, outgoing.RequestId, outgoing.OperatorUserId, outgoing.Body, outgoing.RequestedAtUtc,
            outgoing.State, outgoing.WaMessageId, Kind: WhatsAppOutgoingPresentationPolicy.Kind(outgoing.Kind),
            QuickReplies: outgoing.QuickReplies.Select(reply => reply.Title).ToArray());
}
