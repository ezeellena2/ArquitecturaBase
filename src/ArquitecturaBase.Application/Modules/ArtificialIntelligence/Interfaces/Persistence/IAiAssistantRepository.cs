using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;

public interface IAiAssistantRepository
{
    Task<IReadOnlyList<AiConversation>> ListConversationsAsync(IReadOnlyCollection<Guid> conversationIds, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiAssistantTurn>> ListNamedTurnsAsync(Guid ownerUserId, IReadOnlyCollection<Guid> turnIds, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiAssistantNamedReceiptRow>> ListNamedReceiptsAsync(Guid ownerUserId, IReadOnlyCollection<Guid> requestIds, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiAssistantToolExecution>> ListToolsAsync(IReadOnlyCollection<Guid> turnIds, CancellationToken cancellationToken);
    Task LockBudgetAsync(CancellationToken cancellationToken);
    Task LockActorAsync(Guid ownerUserId, CancellationToken cancellationToken);
    Task LockConversationAsync(Guid conversationId, CancellationToken cancellationToken);
    Task<AiConversation?> GetConversationAsync(Guid ownerUserId, Guid conversationId, CancellationToken cancellationToken);
    Task<AiAssistantTurn?> GetTurnAsync(Guid turnId, CancellationToken cancellationToken);
    Task<AiAssistantRequestReceipt?> GetReceiptAsync(Guid ownerUserId, Guid requestId, CancellationToken cancellationToken);
    /// <summary>The oldest pending turns, up to <paramref name="limit"/>: the claim takes the first one this version understands (I4).</summary>
    Task<IReadOnlyList<AiAssistantTurn>> ListPendingAsync(int limit, CancellationToken cancellationToken);
    /// <summary>Returns the active actor/channel/conversation reservation; null preserves the unscoped group and audio normalization does not reserve it.</summary>
    Task<AiAssistantTurn?> GetActiveForActorChannelAsync(Guid ownerUserId, string channelId, Guid? channelConversationId, CancellationToken cancellationToken);
    Task<AiAssistantTurn?> GetActiveForConversationAsync(Guid conversationId, CancellationToken cancellationToken);
    Task<int> CountTurnsAsync(Guid conversationId, CancellationToken cancellationToken);
    /// <summary>The spreadsheet of the latest turn of the conversation that has one, own or inherited, even once its content was purged.</summary>
    Task<AiAssistantAttachmentRow?> FindLatestAttachmentAsync(Guid conversationId, CancellationToken cancellationToken);
    /// <summary>The turns of the person's conversation that named a recording or hold a file, with the key of its copy (I2).</summary>
    Task<IReadOnlyList<AiAssistantNamedSourceRow>> ListNamedSourcesAsync(Guid ownerUserId, Guid conversationId, CancellationToken cancellationToken);
    /// <summary>
    /// The day's acceptances and the active work. Document readings count apart: with <paramref name="isDocument"/>, the actor's in every
    /// channel and the installation's; without it, those of interpretations and audio (by channel and kind when both are given), never readings.
    /// A receipt whose turn expired without reserving a step does not count (I1). The day is the business's, between
    /// <paramref name="fromUtc"/> and <paramref name="toUtc"/> (RC5).
    /// </summary>
    Task<AiAssistantBudgetCounts> CountBudgetAsync(Guid ownerUserId, DateTime fromUtc, DateTime toUtc, string? channelId, bool? isAudio, bool isDocument,
        CancellationToken cancellationToken);
    /// <summary>The turns running in the whole installation: the only count the claim uses, without the day's receipts (I19).</summary>
    Task<int> CountRunningAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<AiAssistantTurn>> ListExpiredAsync(DateTime nowUtc, int pendingSeconds, int graceSeconds, int limit, CancellationToken cancellationToken);
    /// <summary>
    /// Turns whose content goes: expired, of a removed conversation or of a deleted account, and a Home recording or reading submitted
    /// before <see cref="AiAssistantUnnamedSources.SubmittedBeforeUtc"/> that no turn of an active conversation named (I2). RC1-A: with
    /// the Home days shortened below the ceiling (a home retention, not null), also Home content submitted before its cut.
    /// </summary>
    Task<IReadOnlyList<AiAssistantTurn>> ListPurgeableAsync(DateTime nowUtc, AiAssistantUnnamedSources unnamed, AiAssistantHomeRetention? home, int limit,
        CancellationToken cancellationToken);
    /// <summary>The conversations a deleted account has not retired yet, with or without content left (I3).</summary>
    Task<IReadOnlyList<AiConversation>> ListDeletedOwnerConversationsAsync(int limit, CancellationToken cancellationToken);
    /// <summary>
    /// The conversations, of Home or another channel, without active turns, with all their content expired and no receipt still valid, even
    /// if nobody removed them (I3); a removed Home one does not wait for its receipts. RC1-A: with the Home days shortened, a Home turn
    /// accepted before the cut no longer holds its conversation, even if its content went earlier with the expiry it was saved with.
    /// </summary>
    Task<IReadOnlyList<AiConversation>> ListRemovableConversationsAsync(DateTime nowUtc, AiAssistantHomeRetention? home, int limit,
        CancellationToken cancellationToken);
    /// <summary>
    /// Expired receipts. RC1-A: with the Home days shortened below the ceiling, also the Home receipts accepted before its cut. I1: never
    /// one accepted since <paramref name="businessDayStartUtc"/>, which counts in the quotas of the day in course.
    /// </summary>
    Task<IReadOnlyList<AiAssistantRequestReceipt>> ListExpiredReceiptsAsync(DateTime nowUtc, DateTime businessDayStartUtc, AiAssistantHomeRetention? home,
        int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<AiAssistantToolExecution>> ListToolsAsync(Guid turnId, CancellationToken cancellationToken);
    void AddConversation(AiConversation conversation);
    /// <summary>
    /// Adds the turn and, with the outbox of the unit of work in course (ADR 0039), its notice to the assistant's queue and the close
    /// at its time for when it stops waiting for a place: nobody who adds a turn can forget them.
    /// </summary>
    void AddTurn(AiAssistantTurn turn);

    /// <summary>
    /// ADR 0039: adds to the unit of work in course the close of the turn at its time: a pending one when it stops waiting for
    /// a place, a running one at its deadline and grace.
    /// </summary>
    void AddExpiry(AiAssistantTurn turn);
    void AddReceipt(AiAssistantRequestReceipt receipt);
    void AddTool(AiAssistantToolExecution execution);
    void RemoveTool(AiAssistantToolExecution execution);
    void RemoveReceipt(AiAssistantRequestReceipt receipt);
    void RemoveConversation(AiConversation conversation);
    /// <summary>PR12: the turns of these conversations that reached the provider, to add them to their month before removing them.</summary>
    Task<IReadOnlyList<AiUsageTurnRow>> ListTurnUsageAsync(IReadOnlyCollection<Guid> conversationIds, CancellationToken cancellationToken);
    Task<AiUsageMonth?> GetUsageMonthAsync(DateOnly month, AiProvider provider, string model, CancellationToken cancellationToken);
    void AddUsageMonth(AiUsageMonth usage);
}
