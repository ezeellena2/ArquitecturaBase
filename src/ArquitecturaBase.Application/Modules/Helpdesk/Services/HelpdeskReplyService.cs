using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// El alta de la respuesta de quien pidió: valida, y en un solo límite lee el pedido (sólo el suyo existe, y con su ticket) y
/// guarda la respuesta «Enviando»; después del commit despierta al worker, que la manda a Jira.
/// </summary>
internal sealed class HelpdeskReplyService(
    IRequestValidator validator,
    ICurrentUser currentUser,
    IHelpdeskRequestRepository requests,
    IHelpdeskReplyRepository replies,
    IHelpdeskDispatchSignal signal,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<HelpdeskReplyService> logger) : IHelpdeskReplyService
{
    public Task<Result<HelpdeskMessageResponse>> CreateAsync(Guid requestId, ReplyToHelpdeskRequestRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<HelpdeskMessageResponse>>(logger, "CreateHelpdeskReply", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError) return validationError;
            var userId = currentUser.UserId ?? throw new InvalidOperationException("Replying to a support request needs a signed-in user.");

            var created = await unitOfWork.ExecuteInTransactionAsync<Result<HelpdeskMessageResponse>>(async ct =>
            {
                // A request of someone else does not exist for this person.
                if (await requests.GetAsync(requestId, ct) is not { } found || found.RequesterUserId != userId)
                {
                    return HelpdeskRequestErrors.NotFound;
                }

                var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
                var reply = HelpdeskReply.Create(found, found.RequesterUserId, found.RequesterName, request.Text, nowUtc);
                if (reply.IsFailure) return reply.Error;

                replies.Add(reply.Value);
                return new HelpdeskMessageResponse(reply.Value.Id, HelpdeskRequestCodes.Requester, reply.Value.Text, nowUtc,
                    HelpdeskRequestCodes.Of(reply.Value.State));
            }, CommitPolicy.OnSuccess, cancellationToken);
            if (created.IsFailure) return created;

            signal.Notify();
            return created;
        });
    }
}
