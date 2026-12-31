using System.Diagnostics.Metrics;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Integrations.Assistant;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.SystemQueries;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantObservationPolicy(AiAssistantAccessGuard guard, AiAssistantCapabilityCatalogPolicy catalog,
    IAssistantCapabilityExecutor capabilities, AiAssistantLimits limits, TimeProvider timeProvider)
{
    private static readonly Meter _meter = new("ArquitecturaBase.AiAssistant", "1.0");
    private static readonly Histogram<double> _toolLatency = _meter.CreateHistogram<double>("ai.assistant.tool.duration", "s");

    // One capability call, from the model or preloaded, authorized, bounded and observed the same way. A recoverable read failure is an
    // unavailable result, durable progress that never authorizes a proposal or an absence; validation, authorization and cancellation end it.
    public async Task<Result<Observation>> ObserveAsync(AiAssistantExecutionContextResponse context, AssistantChannelContext channelContext,
        AssistantCapabilityReference reference, AssistantCapabilityDefinition definition, string callId, string arguments, int ordinal, int bytes,
        AssistantExternalToolOffer? offer, CancellationToken cancellationToken)
    {
        var required = offer is null ? definition.RequiredPermissions : new AssistantPermissionRequirements(
            [.. definition.RequiredPermissions.Actor.Append(offer.RequiredPermission).Distinct(StringComparer.Ordinal)], definition.RequiredPermissions.Subject);
        var channel = channelContext with { RequiredPermissions = required };
        if ((await guard.AuthorizeAsync(channel, cancellationToken)).IsFailure) return AiAssistantErrors.ToolRejected;
        if (Encoding.UTF8.GetByteCount(arguments) > definition.Budget.InputBytes) return AiAssistantErrors.LimitExceeded;
        // The provider has not observed this batch's fresh reads yet. Only prior confirmed steps, or the preloads, may authorize a proposal.
        if (context.ObservedReads.Any(r => r.TurnId != context.Claim.TurnId)) return AiAssistantErrors.ToolRejected;
        var observedReads = offer is not null || reference == AssistantReadProposal.Reference ? [] : context.ObservedReads
            .Where(read => catalog.Find(read.Capability)?.ExternalToolFamily != true).ToArray();
        var request = new AssistantCapabilityRequest(context.Claim.TurnId, channelContext, reference, arguments, observedReads)
            { Attachment = context.Attachment, Document = context.Document, ExternalTool = offer, ExecutionState = context.CapabilityState };
        var toolName = offer?.Name ?? reference.Id;
        if (reference == AssistantReadProposal.Reference && !await catalog.AllowsPersonalReadAsync(channelContext, cancellationToken))
            return AiAssistantErrors.ToolRejected;
        var remaining = context.Claim.DeadlineAtUtc - timeProvider.GetUtcNow().UtcDateTime;
        if (remaining <= TimeSpan.Zero) return AiAssistantErrors.Expired;
        var timeoutLimit = TimeSpan.FromSeconds(reference == AssistantReadProposal.Reference
            ? definition.Budget.TimeoutSeconds : Math.Min(limits.ToolTimeoutSeconds, definition.Budget.TimeoutSeconds));
        using var timeout = new CancellationTokenSource(remaining < timeoutLimit ? remaining : timeoutLimit, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var started = timeProvider.GetTimestamp();
        Result<AssistantCapabilityResponse> result;
        try { result = await capabilities.ExecuteAsync(request, linked.Token); }
        catch (IOException) when (definition.Kind == AssistantCapabilityKind.Read && !cancellationToken.IsCancellationRequested)
        { result = AiAssistantErrors.ContentUnavailable; }
        catch (TimeoutException) when (definition.Kind == AssistantCapabilityKind.Read && !cancellationToken.IsCancellationRequested)
        { result = AiAssistantErrors.ContentUnavailable; }
        catch (OperationCanceledException) when (definition.Kind == AssistantCapabilityKind.Read && timeout.IsCancellationRequested
            && !cancellationToken.IsCancellationRequested && timeProvider.GetUtcNow().UtcDateTime < context.Claim.DeadlineAtUtc)
        { result = AiAssistantErrors.ContentUnavailable; }
        finally { _toolLatency.Record(timeProvider.GetElapsedTime(started).TotalSeconds, new KeyValuePair<string, object?>("tool", definition.Id)); }
        cancellationToken.ThrowIfCancellationRequested();
        var readTimedOut = definition.Kind == AssistantCapabilityKind.Read && timeout.IsCancellationRequested
            && timeProvider.GetUtcNow().UtcDateTime < context.Claim.DeadlineAtUtc;
        if (readTimedOut) result = AiAssistantErrors.ContentUnavailable;
        else linked.Token.ThrowIfCancellationRequested();
        if (timeProvider.GetUtcNow().UtcDateTime >= context.Claim.DeadlineAtUtc) return AiAssistantErrors.Expired;
        if (result.IsFailure) return Failed(result, reference, definition, required, callId, toolName, ordinal, bytes);
        return Observed(context, result, reference, definition, required, observedReads, callId, toolName, ordinal, bytes, offer);
    }

    private Result<Observation> Failed(Result<AssistantCapabilityResponse> result, AssistantCapabilityReference reference,
        AssistantCapabilityDefinition definition, AssistantPermissionRequirements required, string callId, string toolName, int ordinal, int bytes)
    {
        if (definition.Kind == AssistantCapabilityKind.Read
            && result.Error.Type is not (ErrorType.Validation or ErrorType.Unauthorized or ErrorType.Forbidden))
        {
            var unavailableJson = JsonSerializer.Serialize(new { state = "unavailable", code = result.Error.Code }, AiAssistantResponsePolicy.JsonOptions);
            var unavailableBytes = Encoding.UTF8.GetByteCount(unavailableJson);
            if (unavailableBytes > Math.Min(limits.ToolResultBytes, definition.Budget.OutputBytes)
                || bytes + unavailableBytes > limits.ToolAggregateBytes) return AiAssistantErrors.LimitExceeded;
            var unavailable = new AiAssistantObservedTool(ordinal, callId, reference.Id, definition.Version,
                required.Actor, null, unavailableJson, unavailableBytes)
            { State = "unavailable", ObservedAtUtc = timeProvider.GetUtcNow().UtcDateTime, Kind = AssistantCapabilityKind.Read };
            return new Observation(new(callId, toolName, unavailableJson), unavailable, [], null, null);
        }
        return result.Error;
    }

    private Result<Observation> Observed(AiAssistantExecutionContextResponse context, Result<AssistantCapabilityResponse> result,
        AssistantCapabilityReference reference, AssistantCapabilityDefinition definition, AssistantPermissionRequirements required,
        IReadOnlyList<AssistantObservedRead> observedReads, string callId, string toolName, int ordinal, int bytes, AssistantExternalToolOffer? offer)
    {
        if (result.Value.ItemCount < 0 || result.Value.ItemCount > definition.Budget.MaximumItems) return AiAssistantErrors.LimitExceeded;
        var payloadJson = JsonSerializer.Serialize(result.Value.Payload, result.Value.Payload.GetType(), AiAssistantResponsePolicy.JsonOptions);
        if (catalog.ParseOutput(reference, payloadJson).IsFailure) return AiAssistantErrors.InvalidOutput;
        var payload = JsonSerializer.SerializeToElement(result.Value.Payload, result.Value.Payload.GetType(), AiAssistantResponsePolicy.JsonOptions);
        // A rejected proposal goes back to the model with its reasons; it gets no Id, so it can never be selected.
        var proposalId = definition.Kind == AssistantCapabilityKind.Proposal && result.Value.State != "rejected" ? Guid.NewGuid() : (Guid?)null;
        // Home retains its existing state/evidence bytes; other owners expose only their typed payload.
        var json = offer is not null
            ? JsonSerializer.Serialize(new { result.Value.State, trust = "external-untrusted", payload }, AiAssistantResponsePolicy.JsonOptions)
            : result.Value.Payload is AssistantSystemQueryPayload ? payloadJson : proposalId is { } id
            ? JsonSerializer.Serialize(new { result.Value.State, proposalId = id, payload }, AiAssistantResponsePolicy.JsonOptions)
            : JsonSerializer.Serialize(new { result.Value.State, payload }, AiAssistantResponsePolicy.JsonOptions);
        var resultBytes = Encoding.UTF8.GetByteCount(json);
        if (resultBytes > Math.Min(limits.ToolResultBytes, definition.Budget.OutputBytes) || bytes + resultBytes > limits.ToolAggregateBytes) return AiAssistantErrors.LimitExceeded;
        foreach (var evidence in result.Value.Evidences)
            if (evidence.SourceId != reference.Id || evidence.SourceVersion != definition.Version || evidence.Id == Guid.Empty ||
                evidence.RequiredPermissions.Except(required.Actor, StringComparer.Ordinal).Any()) return AiAssistantErrors.InvalidOutput;
        var tool = new AiAssistantObservedTool(ordinal, callId, reference.Id, definition.Version,
            required.Actor, (result.Value.Evidences.Count == 0 ? null : result.Value.Evidences[0]), json, resultBytes)
        { State = result.Value.State, ObservedAtUtc = timeProvider.GetUtcNow().UtcDateTime, Kind = definition.Kind,
            ProposalId = proposalId, ReadOrdinals = observedReads.Select(r => r.Ordinal).ToArray() };
        AssistantObservedProposal? proposal = proposalId is { } generatedId
            ? new(context.Claim.TurnId, generatedId, reference, result.Value.Payload, definition.Role) { ObservedReads = observedReads } : null;
        AssistantObservedRead? read = proposal is null && definition.Kind == AssistantCapabilityKind.Read
            ? new(context.Claim.TurnId, ordinal, reference, result.Value.Payload) : null;
        return new Observation(new(callId, toolName, json), tool, result.Value.Evidences, read, proposal);
    }

    internal sealed record Observation(LlmToolResult Result, AiAssistantObservedTool Tool, IReadOnlyList<SystemQueryEvidence> Evidences,
        AssistantObservedRead? Read, AssistantObservedProposal? Proposal);
}
