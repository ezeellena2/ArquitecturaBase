using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantStepScopePolicy(AiAssistantAccessGuard guard, AiAssistantCapabilityCatalogPolicy catalog)
{
    // The step belongs to the person and the channel of the turn, and they still have its permissions.
    public async Task<Result> AuthorizeAsync(AiAssistantExecutionContextResponse context, CancellationToken cancellationToken)
    {
        var profile = context.ExecutionProfile;
        if (profile is null || profile.ChannelContext.ActorUserId != context.Claim.OwnerUserId ||
            profile.ChannelContext.ChannelId != context.Turn.ChannelId) return AiAssistantErrors.ContentBlocked;
        return await guard.AuthorizeCapturedAsync(profile.ChannelContext, cancellationToken);
    }

    // Preloads and previous provider calls can outlive the channel's permission to offer a personal read.
    public async Task<Result<LlmConversationRequest>> ProviderRequestAsync(AiAssistantExecutionContextResponse context, CancellationToken cancellationToken)
    {
        var request = context.ProviderRequest;
        var query = AssistantReadProposal.Reference.Id;
        // A continuation carries the read result even when the only tool left is business_answer.
        var continuing = context.Claim.ContinuingPersonalRead;
        if (!continuing && !request.Tools.Any(tool => tool.Name == query)) return request;
        var profile = context.ExecutionProfile!;
        if (await catalog.AllowsPersonalReadAsync(profile.ChannelContext, cancellationToken))
        {
            // Refinements stay on one source. A correction keeps the last receipt even without a new tool observation.
            if (continuing && (context.Proposals is not [.., var last] ||
                !await catalog.CanContinuePersonalReadAsync(profile.ChannelContext, last, cancellationToken)))
                return AiAssistantErrors.ToolRejected;
            return request;
        }
        if (continuing || request.PreferredToolName == query) return AiAssistantErrors.ToolRejected;
        return request with
        {
            Tools = request.Tools.Where(tool => tool.Name != query).ToArray(),
            SystemPrompt = request.SystemPrompt.Replace(AiAssistantToolListPolicy.PersonalReadInstructions(profile), "", StringComparison.Ordinal)
        };
    }

    // The offer is no longer the one the turn sealed, or the turn carries something private.
    public static bool Rejects(AssistantExternalToolOffer offer, AiAssistantExecutionContextResponse context, AiAssistantExecutionProfileSnapshot profile) =>
        !AiAssistantCapabilityCatalogPolicy.IsExternalToolScope(profile.ChannelContext, profile.Attachment) ||
            context.InheritedPrivateContext || context.Turn.AttachmentKey is not null || context.Attachment is not null || context.Document is not null ||
            !profile.ChannelContext.AllowedCapabilities.Contains(offer.Capability) ||
            !profile.ChannelContext.RequiredPermissions.Actor.Contains(offer.RequiredPermission, StringComparer.Ordinal) ||
            profile.ExternalTools?.Contains(AiAssistantCapabilityCatalogPolicy.Reserve(offer)) != true;

    internal enum ToolScope { Shared, Internal, External }

    public static ToolScope ScopeOf(AssistantCapabilityDefinition definition) => definition.ExternalToolFamily ? ToolScope.External
        : definition.ReadsSensitiveInternalData || definition.Kind == AssistantCapabilityKind.Proposal ? ToolScope.Internal : ToolScope.Shared;

    public ToolScope ScopeOf(AiAssistantExecutionContextResponse context) =>
        context.ObservedTools.Select(tool => catalog.Find(new(tool.ToolId, tool.Version)))
            .Where(definition => definition is not null).Select(definition => ScopeOf(definition!)).FirstOrDefault(scope => scope != ToolScope.Shared);

    public static bool Conflicts(ToolScope current, ToolScope next) =>
        current != ToolScope.Shared && next != ToolScope.Shared && current != next;

    public LlmConversationRequest WithToolScope(LlmConversationRequest request, AiAssistantExecutionContextResponse context, ToolScope scope)
    {
        if (context.ExternalTools.Count == 0 || scope == ToolScope.Shared) return request;
        var channel = context.ExecutionProfile!.ChannelContext;
        bool Allowed(LlmToolDefinition tool)
        {
            // M11 (ADR 0042): external tools answer in a single batch per turn. Once the model saw an external result, no external
            // tool is offered again, of that connection or another, so an untrusted result cannot send data or the question to a
            // server. The calls of one batch were chosen together, before any result.
            if (context.ExternalTools.Any(offer => offer.Name == tool.Name)) return false;
            if (scope != ToolScope.External) return true;
            if (tool.Name == "assistant_proposal") return false;
            var reference = channel.AllowedCapabilities.SingleOrDefault(reference => reference.Id == tool.Name);
            return reference is null || catalog.Find(reference) is not { } definition || ScopeOf(definition) != ToolScope.Internal;
        }
        var readOnly = scope == ToolScope.External && channel.AllowedTerminals.Contains(new AssistantTerminalReference("assistant_answer", 2));
        return request with { Tools = request.Tools.Where(Allowed).Select(tool => readOnly && tool.Name == "assistant_answer"
            ? AiAssistantToolListPolicy.ReadOnlyAnswer(tool, context.Turn.Culture) : tool).ToArray() };
    }
}
