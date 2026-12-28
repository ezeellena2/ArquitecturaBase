using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Resources;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantPreloadPolicy(AiAssistantCapabilityCatalogPolicy catalog, AiAssistantStepScopePolicy scopes,
    AiAssistantObservationPolicy observations, AiAssistantLimits limits)
{
    // Casos del asistente: the reads the channel declared run once, in order, before the first step. They are observed reads like any
    // other, numbered from the first ordinal and recorded with the first step, and they go at the start of the request as data, with
    // each one's description, because they are never tools. A technical purpose has none.
    public async Task<Result<AiAssistantExecutionContextResponse>> PreloadAsync(AiAssistantExecutionContextResponse context, CancellationToken cancellationToken)
    {
        var profile = context.ExecutionProfile;
        if (profile is null || AiAssistantChannelPolicy.IsTechnical(profile.Purpose) || profile.ChannelContext.PreloadedCapabilities is not { Count: > 0 } preloads)
            return context;
        var tools = context.ObservedTools.ToList();
        var reads = context.ObservedReads.ToList();
        var evidences = context.Evidences.ToList();
        var preloaded = new List<AiAssistantObservedTool>();
        var blocks = new List<object>();
        var bytes = context.ToolBytes;
        var culture = CultureInfo.GetCultureInfo(context.Turn.Culture);
        var previousCulture = CultureInfo.CurrentCulture;
        var previousUiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = culture;
            foreach (var reference in preloads)
            {
                if (catalog.Find(reference) is not { Kind: AssistantCapabilityKind.Read, ExternalToolFamily: false } definition) return AiAssistantErrors.ToolRejected;
                var ordinal = tools.Count + 1;
                var outcome = await observations.ObserveAsync(context, profile.ChannelContext, reference, definition, "preload-" + ordinal.ToString(CultureInfo.InvariantCulture),
                    "{}", ordinal, bytes, null, cancellationToken);
                if (outcome.IsFailure) return outcome.Error;
                var observation = outcome.Value;
                bytes += observation.Tool.Bytes;
                tools.Add(observation.Tool);
                preloaded.Add(observation.Tool);
                evidences.AddRange(observation.Evidences);
                if (observation.Read is { } read) reads.Add(read);
                blocks.Add(new { capability = reference.Id, reference.Version, definition.Description,
                    result = JsonSerializer.Deserialize<JsonElement>(observation.Result.ResultJson) });
            }
        }
        finally { CultureInfo.CurrentCulture = previousCulture; CultureInfo.CurrentUICulture = previousUiCulture; }
        var block = AssistantTexts.Prompt("Prompt.PreloadedReads", context.Turn.Culture) + "\n" + JsonSerializer.Serialize(blocks, AiAssistantResponsePolicy.JsonOptions);
        var request = scopes.WithToolScope(context.ProviderRequest with { Messages = [new("user", block), .. context.ProviderRequest.Messages] },
            context, scopes.ScopeOf(context with { ObservedTools = tools }));
        if (AiAssistantContextPolicy.RequestBytes(request) > limits.ContextBytes) return AiAssistantErrors.LimitExceeded;
        return context with { ProviderRequest = request, ObservedTools = tools, ObservedReads = reads, Evidences = evidences, ToolBytes = bytes,
            PreloadedTools = preloaded };
    }
}
