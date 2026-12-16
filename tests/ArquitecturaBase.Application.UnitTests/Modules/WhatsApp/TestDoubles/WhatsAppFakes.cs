using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.TestDoubles;

/// <summary>
/// Lo que hicieron los dos repositorios, en orden: cada clave de lock que se tomó y cada lectura. Así un test puede
/// ver no solo qué se bloqueó, sino si se bloqueó antes de mirar.
/// </summary>
internal sealed class LockLog
{
    private const string ReadPrefix = "read:";

    /// <summary>Todo, en orden: las claves de los locks y las lecturas ("read:" y el método).</summary>
    public List<string> Events { get; } = [];

    /// <summary>Solo las claves de los locks, en el orden en que se tomaron.</summary>
    public List<string> Keys => [.. Events.Where(entry => !IsRead(entry))];

    public static bool IsRead(string entry) => entry.StartsWith(ReadPrefix, StringComparison.Ordinal);

    /// <summary>Si no es null, tomar el lock fuera de la transacción lanza (ver <see cref="TransactionGuard"/>).</summary>
    public Func<bool>? InTransaction { get; set; }

    public void Lock(IEnumerable<string> keys)
    {
        TransactionGuard.Require(InTransaction);
        Events.AddRange(keys);
    }

    public void Read(string method) => Events.Add(ReadPrefix + method);
}

internal sealed class InMemoryWhatsAppContactRepository(LockLog locks) : IWhatsAppContactRepository
{
    /// <summary>Los que ya estaban guardados.</summary>
    public List<WhatsAppContact> Contacts { get; } = [];

    /// <summary>Los que agregó el caso de uso. Como en EF, no aparecen en las consultas hasta que se guardan.</summary>
    public List<WhatsAppContact> Added { get; } = [];

    public Task LockAsync(IReadOnlyCollection<string> userIdentifiers, IReadOnlyCollection<string> waIds, CancellationToken cancellationToken)
    {
        locks.Lock(userIdentifiers.Select(id => "user:" + id));
        locks.Lock(waIds.Select(id => "wa:" + id));

        return Task.CompletedTask;
    }

    public Task<WhatsAppContact?> GetByUserIdentifierAsync(string userIdentifier, CancellationToken cancellationToken)
    {
        locks.Read(nameof(GetByUserIdentifierAsync));

        return Task.FromResult(Contacts.SingleOrDefault(contact => contact.UserIdentifier == userIdentifier));
    }

    public Task<WhatsAppContact?> GetLatestByWaIdAsync(string waId, CancellationToken cancellationToken)
    {
        locks.Read(nameof(GetLatestByWaIdAsync));

        return Task.FromResult(Contacts.Where(contact => contact.WaId == waId).MaxBy(contact => contact.LastInboundAtUtc));
    }

    /// <summary>Los contactos que está procesando otra instancia: <see cref="GetForProcessingAsync"/> no los devuelve.</summary>
    public HashSet<Guid> LockedElsewhere { get; } = [];

    public Task<WhatsAppContact?> GetForProcessingAsync(Guid contactId, CancellationToken cancellationToken)
    {
        locks.Lock(["processing:" + contactId]);

        return Task.FromResult(LockedElsewhere.Contains(contactId)
            ? null
            : Contacts.SingleOrDefault(contact => contact.Id == contactId));
    }

    public Task LockForNumberChangeAsync(Guid userId, string? waId, CancellationToken cancellationToken)
    {
        locks.Lock(waId is null ? ["number-change:" + userId] : ["number-change:" + userId, "number-change:wa:" + waId]);

        return Task.CompletedTask;
    }

    public Task<WhatsAppContact?> GetByUserIdAsync(Guid userId, CancellationToken cancellationToken)
    {
        locks.Read(nameof(GetByUserIdAsync));

        return Task.FromResult(Contacts.SingleOrDefault(contact => contact.UserId == userId));
    }

    public Task<WhatsAppContact?> GetByUserIdForUnlinkAsync(Guid userId, CancellationToken cancellationToken)
    {
        locks.Lock(["unlink:" + userId]);

        return Task.FromResult(Contacts.SingleOrDefault(contact => contact.UserId == userId));
    }

    public void Add(WhatsAppContact contact) => Added.Add(contact);
}

/// <summary>Lee el chat del perfil sobre los contactos guardados del repositorio en memoria, como la consulta de EF.</summary>
internal sealed class InMemoryWhatsAppContactReader(InMemoryWhatsAppContactRepository repository) : IWhatsAppContactReader
{
    public Task<WhatsAppProfileChatRow> FindProfileChatAsync(Guid userId, string waId, CancellationToken cancellationToken)
    {
        var linked = repository.Contacts.SingleOrDefault(contact => contact.UserId == userId);

        return Task.FromResult(new WhatsAppProfileChatRow(
            linked?.WaId, linked?.LastInboundAtUtc, repository.Contacts.Any(contact => contact.WaId == waId)));
    }
}

/// <summary>
/// Los mensajes guardados en memoria. Las respuestas de Flow pendientes vencen con el reloj del test (<paramref name="clock"/>), con la
/// espera escalonada después de fallar, como en el lector real.
/// </summary>
internal sealed class InMemoryWhatsAppMessageRepository(LockLog locks, TimeProvider? clock = null) : IWhatsAppMessageRepository
{
    public Task<IReadOnlyList<WhatsAppMessage>> ListLocationAnswersAsync(Guid contactId, DateTime sinceUtc, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<WhatsAppMessage>>([]);
    private readonly List<WhatsAppDeliveryReceipt> receipts = [];
    public Task<WhatsAppDeliveryReceipt?> GetReceiptAsync(string waMessageId, CancellationToken cancellationToken) =>
        Task.FromResult(receipts.SingleOrDefault(item => item.WaMessageId == waMessageId));
    public Task<IReadOnlyList<WhatsAppDeliveryReceipt>> ListReceiptsAsync(IReadOnlyCollection<string> waMessageIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WhatsAppDeliveryReceipt>>([.. receipts.Where(item => waMessageIds.Contains(item.WaMessageId))]);
    public void Add(WhatsAppDeliveryReceipt receipt) => receipts.Add(receipt);
    /// <summary>Los que ya estaban guardados.</summary>
    public List<WhatsAppMessage> Messages { get; } = [];

    /// <summary>Los que agregó el caso de uso.</summary>
    public List<WhatsAppMessage> Added { get; } = [];

    public Task LockAsync(IReadOnlyCollection<string> waMessageIds, CancellationToken cancellationToken)
    {
        locks.Lock(waMessageIds.Select(id => "message:" + id));

        return Task.CompletedTask;
    }

    public Task<IReadOnlySet<string>> ListExistingIdsAsync(IReadOnlyCollection<string> waMessageIds, CancellationToken cancellationToken)
    {
        locks.Read(nameof(ListExistingIdsAsync));

        return Task.FromResult<IReadOnlySet<string>>(Messages
            .Select(message => message.WaMessageId)
            .Where(waMessageIds.Contains)
            .ToHashSet(StringComparer.Ordinal));
    }

    public Task<IReadOnlyList<WhatsAppMessage>> ListOutboundAsync(IReadOnlyCollection<string> waMessageIds, CancellationToken cancellationToken)
    {
        locks.Read(nameof(ListOutboundAsync));

        return Task.FromResult<IReadOnlyList<WhatsAppMessage>>(Messages
            .Where(message => message.Direction == WhatsAppMessageDirection.Outbound && waMessageIds.Contains(message.WaMessageId))
            .ToList());
    }

    public Task<IReadOnlyList<Guid>> ListContactsWithPendingInboundAsync(
        IReadOnlyCollection<Guid> excluded,
        int limit,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<Guid>>(Pending()
            .GroupBy(message => message.ContactId!.Value)
            .Where(group => !excluded.Contains(group.Key))
            .OrderBy(group => group.Min(message => message.OccurredAtUtc))
            .Take(limit)
            .Select(group => group.Key)
            .ToList());

    public Task<IReadOnlyList<WhatsAppMessage>> ListPendingInboundAsync(Guid contactId, CancellationToken cancellationToken)
    {
        locks.Read(nameof(ListPendingInboundAsync));

        return Task.FromResult<IReadOnlyList<WhatsAppMessage>>(Pending()
            .Where(message => message.ContactId == contactId)
            .OrderBy(message => message.OccurredAtUtc)
            .ToList());
    }

    /// <summary>Como el lector real: sólo las que vencen, también las que esperan su reintento después de fallar (H11).</summary>
    public Task<IReadOnlyList<WhatsAppPendingFlowReplyRow>> ListPendingFlowRepliesAsync(int limit, CancellationToken cancellationToken)
    {
        var nowUtc = (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

        return Task.FromResult<IReadOnlyList<WhatsAppPendingFlowReplyRow>>(PendingFlowReplies()
            .Where(message => WhatsAppAcquisitionRetry.NextAttemptAtUtc(message.FlowReplyFirstFailureAtUtc, message.FlowReplyFailureCount, nowUtc) <= nowUtc)
            .Take(limit)
            .Select(message => new WhatsAppPendingFlowReplyRow(message.WaMessageId, message.ContactId!.Value,
                message.OccurredAtUtc, message.ProtectedFlowResponse!)).ToArray());
    }

    /// <summary>Como el lector real: cuándo vence la próxima pendiente, también la que espera su reintento.</summary>
    public Task<DateTime?> FindNextFlowReplyAttemptAtAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        var pending = PendingFlowReplies().ToArray();

        return Task.FromResult<DateTime?>(pending.Length == 0 ? null : pending.Min(message =>
            WhatsAppAcquisitionRetry.NextAttemptAtUtc(message.FlowReplyFirstFailureAtUtc, message.FlowReplyFailureCount, nowUtc)));
    }

    public Task<WhatsAppMessage?> GetInboundAsync(string waMessageId, CancellationToken cancellationToken) =>
        Task.FromResult(Messages.Concat(Added).SingleOrDefault(message => message.WaMessageId == waMessageId
            && message.Direction == WhatsAppMessageDirection.Inbound));

    public void Add(WhatsAppMessage message) => Added.Add(message);

    private IEnumerable<WhatsAppMessage> Pending() =>
        Messages.Where(message => message.Direction == WhatsAppMessageDirection.Inbound
            && message.Kind != WhatsAppMessageKind.FlowReply && message.ProcessedAtUtc is null);

    private IEnumerable<WhatsAppMessage> PendingFlowReplies() =>
        Messages.Where(message => message.Direction == WhatsAppMessageDirection.Inbound
            && message.Kind == WhatsAppMessageKind.FlowReply && message.ProcessedAtUtc is null
            && message.ContactId != null && message.ProtectedFlowResponse != null);
}

internal sealed record FakeAppName(string Value) : IAppName
{
    public Task<string> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Value);
}

/// <summary>Los estados de los salientes guardados, por id de Meta; guarda qué ids le pidieron.</summary>
internal sealed class FakeWhatsAppMessageReader : IWhatsAppMessageReader
{
    public Task<bool> ExistsContactAsync(Guid contactId, CancellationToken cancellationToken) => Task.FromResult(true);

    public Dictionary<string, WhatsAppMessageStatus?> OutboundStatuses { get; } = new(StringComparer.Ordinal);

    public List<string> Reads { get; } = [];

    public Task<string?> FindLatestInboundTraceAsync(Guid contactId, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

    public Task<WhatsAppMessageStatus?> FindOutboundStatusAsync(string waMessageId, CancellationToken cancellationToken)
    {
        Reads.Add(waMessageId);

        return Task.FromResult(OutboundStatuses.GetValueOrDefault(waMessageId));
    }
}

/// <summary>Guarda lo que se encoló. Con <see cref="Accepts"/> en false, hace de cola llena.</summary>
internal sealed class FakeWhatsAppSendQueue : IWhatsAppSendQueue
{
    public List<WhatsAppOutboundMessage> Messages { get; } = [];

    public bool Accepts { get; set; } = true;

    /// <summary>Corre al encolar, antes de aceptar o no el mensaje: así un test ve qué había pasado hasta ese momento.</summary>
    public Action<WhatsAppOutboundMessage>? WhenEnqueued { get; set; }

    public ValueTask<bool> TryEnqueueAsync(WhatsAppOutboundMessage message, CancellationToken cancellationToken)
    {
        _ = cancellationToken;
        WhenEnqueued?.Invoke(message);

        if (Accepts)
        {
            Messages.Add(message);
        }

        return ValueTask.FromResult(Accepts);
    }
}

internal sealed record FakeWhatsAppAvailability(bool IsEnabled, bool IsWebhookEnabled = false) : IWhatsAppAvailability;
