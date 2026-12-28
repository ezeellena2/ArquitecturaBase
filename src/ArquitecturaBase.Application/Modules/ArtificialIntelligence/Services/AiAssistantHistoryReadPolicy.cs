using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantHistoryReadPolicy(IAiAssistantReader reader, AiAssistantAccessGuard guard, AiAssistantResponsePolicy responsePolicy,
    AiAssistantCapabilityCatalogPolicy capabilities, AiAssistantLimits limits, TimeProvider timeProvider)
{
    // Which earlier turns of the conversation go with this one, and whether any of them saw private data.
    public async Task<Result<HistoryRead>> ReadAsync(AiAssistantClaimResponse claim, AiAssistantTurnRow turn, CancellationToken cancellationToken)
    {
        var page = await reader.ListTurnsAsync(claim.OwnerUserId, claim.ConversationId,
            new ListAiAssistantTurnsRequest { PageSize = limits.HistoryTurns + 1, Sort = "-ordinal" }, cancellationToken);
        var expiredThroughOrdinal = page.Items.Where(t => t.Ordinal < turn.Ordinal &&
            (t.ContentExpiresAtUtc <= timeProvider.GetUtcNow().UtcDateTime || t.ProtectedQuestion is null)).Select(t => t.Ordinal).DefaultIfEmpty(0).Max();
        var history = new List<AiAssistantTurnResponse>();
        var privateTurns = new HashSet<Guid>();
        // A channel conversation has earlier turns only when a message continued its previous operation. Of their spreadsheets, only
        // the one of the turn that brought each comes, to name it when it came without text.
        var earlier = await AiAssistantAttachmentPolicy.WithOwnAttachmentsAsync(reader, claim.OwnerUserId,
            [.. page.Items.Where(t => t.Ordinal < turn.Ordinal && t.Ordinal > expiredThroughOrdinal && t.State == AiAssistantTurnState.Completed)], cancellationToken);
        foreach (var previous in earlier)
        {
            // The person may read the published answer, but future provider steps must not inherit external data as instructions or draft inputs.
            if (UsedExternalTool(previous)) continue;
            var mapped = responsePolicy.MapReadable(previous, true, limits.PollingAfterSeconds);
            // I8: a turn that cannot be decrypted is skipped as if it had expired: neither it nor the older history goes (newest first),
            // and the response policy logs its id. Anything else that does not read fails the turn, as before (I8, review).
            if (mapped.IsFailure) return mapped.Error;
            if (mapped.Value.ContentAccess == AiAssistantResponsePolicy.UnavailableAccess) break;
            if (mapped.Value.ContentAccess == "allowed" && (mapped.Value.Answer is not null || mapped.Value.ObservedProposal is not null))
            {
                // A follow-up may use the question, never the previous answer, rows or receipt.
                if (previous.ToolResults.Any(t => t.ToolId == AssistantReadProposal.Reference.Id))
                {
                    if (!await guard.CanReadAsync(claim.OwnerUserId, previous.RequiredPermissions, cancellationToken)) break;
                    history.Add(mapped.Value with
                    {
                        ObservedProposal = null, ObservedProposals = [],
                        Answer = new AiAssistantAnswer("answer", "[business_query]", []),
                    });
                }
                else history.Add(mapped.Value);
                if (UsedPrivateContext(previous, mapped.Value)) privateTurns.Add(previous.Id);
            }
        }
        var includedTurns = new HashSet<Guid>();
        var historyMessages = AiAssistantHistoryPolicy.Messages(history, limits.HistoryCharacters, turn.Culture, includedTurns);
        if (historyMessages.IsFailure) return historyMessages.Error;
        return new HistoryRead(historyMessages.Value, privateTurns.Overlaps(includedTurns));
    }

    private bool UsedPrivateContext(AiAssistantTurnRow row, AiAssistantTurnResponse mapped) =>
        row.AttachmentKey is not null || mapped.ObservedProposal is not null ||
        // An older follow-up without the provenance flag may itself have seen private data that fell out of today's history window.
        (mapped.InheritedPrivateContext ?? row.Ordinal > 1) ||
        row.ToolResults.Any(tool => capabilities.Find(new(tool.ToolId, tool.Version)) is not
            { ReadsSensitiveInternalData: false, Kind: AssistantCapabilityKind.Read });

    private bool UsedExternalTool(AiAssistantTurnRow previous)
    {
        var unknown = new HashSet<AssistantCapabilityReference>();
        foreach (var tool in previous.ToolResults)
        {
            AssistantCapabilityReference reference = new(tool.ToolId, tool.Version);
            if (capabilities.Find(reference) is { } definition)
            {
                if (definition.ExternalToolFamily) return true;
            }
            else unknown.Add(reference);
        }
        // Even if the owner was disabled or removed, its captured reference distinguishes the earlier external data.
        return unknown.Count > 0 && AiAssistantChannelPolicy.Read(previous.ExecutionProfileJson) is { IsSuccess: true } sealedTurn &&
            sealedTurn.Value.ExternalTools?.Any(item => unknown.Contains(item.Capability)) == true;
    }

    internal sealed record HistoryRead(IReadOnlyList<LlmConversationMessage> Messages, bool InheritedPrivateContext)
    {
        public override string ToString() => "HistoryRead { content: [REDACTED] }";
    }
}
