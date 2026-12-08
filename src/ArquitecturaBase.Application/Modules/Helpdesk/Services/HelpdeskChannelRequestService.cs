using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Assistant;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

internal sealed class HelpdeskChannelRequestService(
    IOptions<HelpdeskOptions> options,
    HelpdeskChannelRequestRecorder recorder,
    IHelpdeskRequestReader reader,
    IMessageOutbox outbox,
    IUnitOfWork unitOfWork,
    ILogger<HelpdeskChannelRequestService> logger) : IHelpdeskChannelRequestService
{
    public async Task<HelpdeskChannelAccessResponse> FindAccessAsync(Guid requesterUserId, CancellationToken cancellationToken)
    {
        OperationLog.Handling(logger, "FindHelpdeskChannelAccess");
        if (!options.Value.IsEnabled)
        {
            OperationLog.Handled(logger, "FindHelpdeskChannelAccess");
            return new HelpdeskChannelAccessResponse(
                new SupportRequestAccess(SupportRequestChannelAvailability.Disabled, false, null, SupportRequestLimits.None));
        }

        var canRequest = await recorder.CanRequestAsync(requesterUserId, cancellationToken);
        var access = new HelpdeskChannelAccessResponse(new SupportRequestAccess(
            SupportRequestChannelAvailability.Available,
            canRequest,
            HelpdeskAssistantCapabilitySource.ProposeRequestReference,
            recorder.Limits()));
        OperationLog.Handled(logger, "FindHelpdeskChannelAccess");
        return access;
    }

    public Task<Result<SupportRequestCreatedResponse>> CreateAsync(
        SupportRequestCreationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<SupportRequestCreatedResponse>>(logger, "CreateHelpdeskChannelRequest", async () =>
        {
            if (!options.Value.IsEnabled) return SupportRequestChannelErrors.NotInstalled;

            var validated = HelpdeskChannelRequestRecorder.ValidateInput(request);
            if (validated.IsFailure) return validated.Error;

            if (await reader.FindByProposalIdAsync(request.ProposalId, cancellationToken) is { } existing)
            {
                return existing.RequesterUserId == request.RequesterUserId
                    ? SupportRequestChannelErrors.AlreadyCreated(existing.Id, existing.TicketKey)
                    : SupportRequestChannelErrors.Invalid;
            }

            var account = await recorder.AuthorizeAccountAsync(request.RequesterUserId, cancellationToken);
            if (account.IsFailure) return account.Error;

            var limitPerHour = options.Value.RequestsPerHour;
            if (await recorder.CheckRateLimitAsync(request.RequesterUserId, limitPerHour, cancellationToken) is { } rateLimited)
            {
                return rateLimited;
            }

            var copied = await recorder.CopyCapturesAsync(request.RequesterUserId, request.Captures, cancellationToken);
            if (copied.IsFailure) return copied.Error;

            Result<HelpdeskRequest> created;
            try
            {
                created = await unitOfWork.ExecuteInTransactionAsync(
                    async ct =>
                    {
                        var recorded = await recorder.RecordInTransactionAsync(request, validated.Value, account.Value, copied.Value, limitPerHour, ct);
                        if (recorded.IsSuccess) outbox.Publish(new HelpdeskDispatchesPending());
                        return recorded;
                    },
                    CommitPolicy.OnSuccess,
                    cancellationToken);
            }
            catch (UniqueConstraintViolationException)
            {
                if (await reader.FindByProposalIdAsync(request.ProposalId, cancellationToken) is { } raced)
                {
                    return raced.RequesterUserId == request.RequesterUserId
                        ? SupportRequestChannelErrors.AlreadyCreated(raced.Id, raced.TicketKey)
                        : SupportRequestChannelErrors.Invalid;
                }

                throw;
            }

            if (created.IsFailure) return created.Error;

            // Without waiting for the ticket (AB-256): the dispatch waits for the classification up to a minute, and the channel's
            // inbound round answers its chats one at a time. The chat answers with the link to the request instead of its number.
            return new SupportRequestCreatedResponse(created.Value.Id, null);
        });
    }
}
