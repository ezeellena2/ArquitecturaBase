using ArquitecturaBase.Application.Common.Logging;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantExecutionService(AiAssistantContextPolicy contexts, AiAssistantPreloadPolicy preloads,
    ILlmConversationClient client, AiAssistantToolStepPolicy steps, AiAssistantStepScopePolicy scopes,
    AiAssistantLimits limits, TimeProvider timeProvider, ILogger<AiAssistantExecutionService> logger) : IAiAssistantExecutionService
{
    public Task<Result<AiAssistantExecutionContextResponse>> PrepareAsync(AiAssistantClaimResponse claim, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<AiAssistantExecutionContextResponse>>(logger, "PrepareAssistant", async () =>
        {
            var prepared = await contexts.PrepareAsync(claim, cancellationToken);
            return prepared.IsFailure ? prepared : await preloads.PreloadAsync(prepared.Value, cancellationToken);
        });

    public Task<Result<LlmConversationResponse>> CallProviderAsync(AiAssistantExecutionContextResponse context, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<LlmConversationResponse>>(logger, "CallProviderAsync", async () =>
        {
            var request = await scopes.ProviderRequestAsync(context, cancellationToken);
            if (request.IsFailure) return request.Error;
            var remaining = context.Claim.DeadlineAtUtc - timeProvider.GetUtcNow().UtcDateTime;
            if (remaining <= TimeSpan.Zero) return AiAssistantErrors.Expired;
            if (AiAssistantContextPolicy.RequestBytes(request.Value) is var requestBytes && requestBytes > limits.ContextBytes)
                return AiAssistantErrors.LimitExceededBy(nameof(AiAssistantLimits.ContextBytes), requestBytes, limits.ContextBytes);
            // A reading has its own timeout, shorter than the turn's deadline; everything else takes a step of the conversation's.
            var step = TimeSpan.FromSeconds(context.ExecutionProfile?.Purpose == AiAssistantPurpose.ReadDocument ? limits.DocumentTimeoutSeconds : limits.ProviderTimeoutSeconds);
            using var timeout = new CancellationTokenSource(remaining < step ? remaining : step, timeProvider);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            return await client.SendAsync(request.Value, linked.Token);
        });

    public Task<Result<AiAssistantAdvanceResponse>> AdvanceAsync(AiAssistantExecutionContextResponse context, LlmConversationResponse response, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<AiAssistantAdvanceResponse>>(logger, "AdvanceAsync", async () =>
        {
            if (context.ExecutionProfile?.Purpose == AiAssistantPurpose.NormalizeAudio)
            {
                var audio = AiAssistantTechnicalOutputPolicy.Audio(response, limits);
                if (audio.IsFailure) return audio.Error;
                var authorized = await scopes.AuthorizeAsync(context, cancellationToken);
                return authorized.IsFailure ? authorized.Error : new AiAssistantAdvanceResponse(context, null, [], response.Usage) { NormalizedAudio = audio.Value };
            }
            if (context.ExecutionProfile?.Purpose == AiAssistantPurpose.ReadDocument)
            {
                var reading = AiAssistantTechnicalOutputPolicy.Document(response, limits);
                if (reading.IsFailure) return reading.Error;
                var authorized = await scopes.AuthorizeAsync(context, cancellationToken);
                return authorized.IsFailure ? authorized.Error : new AiAssistantAdvanceResponse(context, null, [], response.Usage) { DocumentReading = reading.Value };
            }
            var shape = AiAssistantStepShapePolicy.Validate(context, response, limits);
            if (shape.IsFailure) return shape.Error;
            var actor = await scopes.AuthorizeAsync(context, cancellationToken);
            if (actor.IsFailure) return actor.Error;
            var scope = scopes.ScopeOf(context);
            if (AiAssistantBusinessReadPolicy.Closes(context, response)) return AiAssistantBusinessReadPolicy.Close(context, response, limits);
            var query = AiAssistantBusinessReadPolicy.Reads(response);
            if (AiAssistantBusinessReadPolicy.Rejects(context, response, query, scope)) return AiAssistantErrors.ToolRejected;
            if (AiAssistantClosingPolicy.Terminals(response) is { Length: > 0 } terminals)
                return AiAssistantClosingPolicy.Close(context, response, terminals, scope);
            var actions = await steps.RunAsync(context, response, query, scope, cancellationToken);
            if (actions.IsFailure) return actions.Error;
            var step = actions.Value;
            var nextRequest = context.ProviderRequest with { Continuation = response.Continuation, ToolResults = step.Results };
            if (query)
            {
                var read = AiAssistantBusinessReadPolicy.Continue(step, nextRequest, limits);
                if (read.IsFailure) return read.Error;
                (step, nextRequest) = read.Value;
            }
            return new AiAssistantAdvanceResponse(steps.Next(context, response, step, nextRequest, query), null, step.Fresh, response.Usage);
        });
}
