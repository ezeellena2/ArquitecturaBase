using ArquitecturaBase.Application.Common.Exceptions;
using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Configuration;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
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
    IHelpdeskDispatchSignal signal,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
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
                    ct => recorder.RecordInTransactionAsync(request, validated.Value, account.Value, copied.Value, limitPerHour, ct),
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

            signal.Notify();
            return await WaitForTicketAsync(created.Value.Id, cancellationToken);
        });
    }

    private async Task<SupportRequestCreatedResponse> WaitForTicketAsync(Guid requestId, CancellationToken cancellationToken)
    {
        var deadline = timeProvider.GetUtcNow() + HelpdeskRequestService.CreationWait;
        while (true)
        {
            var row = await reader.FindAsync(requestId, cancellationToken)
                ?? throw new InvalidOperationException("The support request just saved cannot be read.");
            if (row.State != HelpdeskRequestCodes.Sending || timeProvider.GetUtcNow() >= deadline)
            {
                return new SupportRequestCreatedResponse(row.Id, row.TicketKey);
            }

            await Task.Delay(HelpdeskRequestService.PollInterval, timeProvider, cancellationToken);
        }
    }
}
