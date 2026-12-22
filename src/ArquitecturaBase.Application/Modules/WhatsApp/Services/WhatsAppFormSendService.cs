using System.Security.Cryptography;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Resources;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed partial class WhatsAppFormSendService(
    WhatsAppFormSendPolicy policy, WhatsAppFlowSessionIssuer sessionIssuer, IWhatsAppFlowSessionRepository sessions,
    IWhatsAppConversationRepository conversations, IRequestValidator validator, ICurrentUser currentUser,
    IUnitOfWork unitOfWork, ILogger<WhatsAppFormSendService> logger) : IWhatsAppFormSendService
{
    private Guid Actor => currentUser.UserId ?? throw new InvalidOperationException("The form sender requires an authenticated operator.");

    public async Task<Result<WhatsAppChatTemplatePreviewResponse>> FindTemplateAsync(Guid contactId, Guid definitionId, Guid versionId,
        CancellationToken cancellationToken)
    {
        var context = await policy.ResolveSelectionAsync(contactId, definitionId, versionId, Actor, null, cancellationToken);
        if (context.IsFailure) return context.Error;
        var template = await policy.FindApprovedTemplateAsync(context.Value, cancellationToken);
        return template.IsFailure ? template.Error : new WhatsAppChatTemplatePreviewResponse(template.Value);
    }

    public Task<Result<WhatsAppOutgoingMessageResponse>> SendAsync(SendWhatsAppFormRequest request, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<WhatsAppOutgoingMessageResponse>>(logger, "SendWhatsAppForm",
            () => SendCoreAsync(request, cancellationToken));

    private async Task<Result<WhatsAppOutgoingMessageResponse>> SendCoreAsync(SendWhatsAppFormRequest request,
        CancellationToken cancellationToken)
    {
        if (await validator.ValidateAsync(request, cancellationToken) is { } error) return error;
        var fingerprint = Fingerprint(request, Actor);
        var existing = await conversations.GetByRequestAsync(request.ContactId, Actor, request.RequestId, cancellationToken);
        if (existing is not null) return await ReplayAsync(existing, fingerprint, cancellationToken);

        var contextResult = await policy.ResolveAsync(request, Actor, cancellationToken);
        if (contextResult.IsFailure) return contextResult.Error;
        var context = contextResult.Value;
        WhatsAppApprovedChatTemplate? template = null;
        if (request.TemplateConsent)
        {
            var approved = await policy.FindApprovedTemplateAsync(context, cancellationToken);
            if (approved.IsFailure) return approved.Error;
            if (!string.Equals(approved.Value.Revision, request.ExpectedTemplateRevision, StringComparison.Ordinal))
                return WhatsAppTemplateErrors.Changed;
            template = approved.Value;
        }
        // The approved template supplies its own body. Otherwise the operator's message or the form's default applies.
        var culture = context.Binding.Culture;
        var body = template?.Body ?? (string.IsNullOrWhiteSpace(request.Message)
            ? DisplayNumbers.Format(culture, FlowTexts.Get("CompleteForm", culture), context.Form.Title(culture))
            : request.Message.Trim());

        return await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var contact = await conversations.GetForUpdateAsync(request.ContactId, ct);
            if (contact is null) return Result.Failure<WhatsAppOutgoingMessageResponse>(WhatsAppChatErrors.NotFound);
            if (contact.ModeRevision != request.ExpectedModeRevision)
                return Result.Failure<WhatsAppOutgoingMessageResponse>(WhatsAppChatErrors.RevisionConflict);
            if (contact.Mode != WhatsAppConversationMode.Manual)
                return Result.Failure<WhatsAppOutgoingMessageResponse>(WhatsAppChatErrors.ManualRequired);
            var destination = policy.ValidateContact(contact, template is not null);
            if (destination.IsFailure) return Result.Failure<WhatsAppOutgoingMessageResponse>(destination.Error);

            var revalidated = await policy.RevalidateAsync(context, request, Actor, ct);
            if (revalidated.IsFailure) return Result.Failure<WhatsAppOutgoingMessageResponse>(revalidated.Error);
            var concurrent = await conversations.GetByRequestAsync(request.ContactId, Actor, request.RequestId, ct);
            if (concurrent is not null) return await ReplayAsync(concurrent, fingerprint, ct);
            if (await conversations.ExistsUnresolvedOutgoingAsync(contact.Id, ct))
                return Result.Failure<WhatsAppOutgoingMessageResponse>(WhatsAppChatErrors.SendPending);

            var preparation = await policy.PrepareAsync(context, ct);
            if (!preparation.CanSend) return Result.Failure<WhatsAppOutgoingMessageResponse>(FlowErrors.CatalogPreparationBlocked);
            if (preparation.Culture != context.Binding.Culture) return Result.Failure<WhatsAppOutgoingMessageResponse>(FlowErrors.FormUnavailable);
            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
            var issue = sessionIssuer.Create(context, request, Actor, fingerprint, token, preparation.Catalogs, template);
            var session = issue.Session;
            sessions.Add(session);
            // W1-A: a form with a location question opens with the location request, and its Flow waits for the location.
            var opened = template is null
                ? WhatsAppFlowLocationPolicy.Open(context.Projection, session, Actor, request.RequestId, body, context.Form.Title(culture), issue.CreatedAtUtc)
                : WhatsAppFlowLocationPolicy.OpenTemplate(session, Actor, request.RequestId, body, issue.CreatedAtUtc);
            foreach (var outgoing in opened) conversations.Add(outgoing);
            return Result.Success(WhatsAppOutgoingPresentationPolicy.Map(opened[0], session));
        }, CommitPolicy.OnSuccess, cancellationToken);
    }

    private async Task<Result<WhatsAppOutgoingMessageResponse>> ReplayAsync(WhatsAppOutgoingMessage outgoing,
        string fingerprint, CancellationToken cancellationToken)
    {
        if (outgoing.Kind is not (WhatsAppOutgoingMessageKind.Flow or WhatsAppOutgoingMessageKind.FlowTemplate or WhatsAppOutgoingMessageKind.LocationRequest)
            || outgoing.FlowSessionId is not { } sessionId)
            return WhatsAppChatErrors.RequestConflict;
        var session = await sessions.GetAsync(sessionId, cancellationToken);
        return session?.RequestFingerprint == fingerprint
            ? Result.Success(WhatsAppOutgoingPresentationPolicy.Map(outgoing, session))
            : Result.Failure<WhatsAppOutgoingMessageResponse>(WhatsAppChatErrors.RequestConflict);
    }

    private static string Fingerprint(SendWhatsAppFormRequest request, Guid actor)
    {
        // An ordinary retry must still match sends persisted before templates existed.
        var bytes = request.TemplateConsent
            ? JsonSerializer.SerializeToUtf8Bytes(new
            {
                Format = 2, Actor = actor, request.ContactId, request.RequestId, request.DefinitionId, request.VersionId,
                request.ExpectedModeRevision, request.ExpectedRecipientContextRevision, request.ExpectedTemplateRevision,
            })
            : JsonSerializer.SerializeToUtf8Bytes(new
            {
                Format = 1, Actor = actor, request.ContactId, request.RequestId, request.DefinitionId, request.VersionId,
                request.ExpectedModeRevision, request.ExpectedRecipientContextRevision, Message = request.Message?.Trim(),
            });
        try { return Convert.ToHexStringLower(SHA256.HashData(bytes)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

}
