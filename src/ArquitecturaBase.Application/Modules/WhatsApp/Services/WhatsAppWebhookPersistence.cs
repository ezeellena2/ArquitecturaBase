using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// Guarda los contactos, los mensajes entrantes y los estados de los salientes de un webhook (sección 7 del spec del
/// ingreso con WhatsApp). Todo es idempotente, porque Meta reintenta durante 7 días y manda los eventos desordenados:
/// un mensaje que ya está guardado es un reintento y no se toca, un estado solo pisa a uno más viejo y un estado de un
/// mensaje que no se guardó se ignora. Siempre termina bien: nada de lo que trae un webhook firmado es un error de
/// quien lo manda, y un error haría que Meta lo reintente durante días.
/// <para>
/// O49: un "failed" con 131052 de un mensaje que no es nuestro es una respuesta de la persona que Meta no pudo entregar. La
/// primera vez que se guarda su recibo, <see cref="WhatsAppFlowLostReplyPolicy"/> reenvía en esta misma transacción los
/// formularios abiertos con archivos de esa persona; un reintento de Meta encuentra el recibo y no reenvía otra vez.
/// </para>
/// <para>
/// Es una excepción al patrón, no el ejemplo a copiar: un servicio al que llama otro servicio (WhatsAppWebhookService),
/// porque es la unidad que se reintenta. Después de un 23505, WhatsAppWebhookRetry la vuelve a correr en un scope
/// nuevo, con su propio límite.
/// </para>
/// </summary>
internal sealed partial class WhatsAppWebhookPersistence(
    IWhatsAppContactRepository contacts,
    IWhatsAppMessageRepository messages,
    IWhatsAppFlowReplyProtector flowReplies,
    IUnitOfWork unitOfWork,
    WhatsAppFlowLostReplyPolicy lostReplies,
    IMessageOutbox outbox,
    ILogger<WhatsAppWebhookPersistence> logger)
    : IWhatsAppWebhookPersistence
{
    public async Task PersistAsync(WhatsAppWebhookBatch batch, CancellationToken cancellationToken)
    {
        if (batch.IsEmpty)
        {
            return;
        }

        // El límite es de esta clase y no de WhatsAppWebhookService: WhatsAppWebhookRetry la vuelve a correr en un scope
        // nuevo después de un 23505, con la unidad de trabajo de ese scope. Si el guardado choca, el rollback suelta los
        // locks antes de que la excepción llegue al webhook, y el reintento no se queda esperando a este.
        var counts = await unitOfWork.ExecuteInTransactionAsync(
            ct => PersistCoreAsync(batch, ct), CommitPolicy.OnSuccess, cancellationToken);

        // El Result no es un resultado de negocio: solo lleva los contadores, porque el límite pide un Result, y
        // siempre es un éxito. Por eso se lee Value sin mirar IsSuccess, cosa que un caso de uso con errores nunca
        // hace: PersistCoreAsync nunca devuelve un error, así que Value no lanza. Si algún día devolviera uno, este
        // Value sería un 500 que Meta reintentaría por días.
        LogReceived(logger, counts.Value.Saved, counts.Value.Repeated, counts.Value.Applied, counts.Value.Ignored);
    }

    private async Task<Result<WebhookCounts>> PersistCoreAsync(WhatsAppWebhookBatch batch, CancellationToken cancellationToken)
    {
        // Antes de mirar nada: dos webhooks simultáneos de la misma persona (un reintento de Meta que se cruza con el
        // original) esperan acá, y el segundo ve lo que guardó el primero. Primero los contactos y después los
        // mensajes, en dos llamadas, como todo el que tome los dos. La persona de una respuesta que Meta no entregó (O49) va con
        // los contactos, porque abajo se le reenvían sus formularios.
        var lost = batch.Statuses.Where(WhatsAppFlowLostReplyPolicy.IsLost).ToArray();
        await contacts.LockAsync(
            Distinct(batch.Messages.Select(message => message.From.UserIdentifier).Concat(lost.Select(status => status.RecipientUserIdentifier))),
            Distinct(batch.Messages.Select(message => message.From.WaId).Concat(lost.Select(status => status.RecipientWaId))),
            cancellationToken);
        await messages.LockAsync(Distinct(batch.Statuses.Select(status => status.WaMessageId)), cancellationToken);

        var (saved, repeated, senders) = await SaveInboundAsync(batch.Messages, cancellationToken);

        // ADR 0039: el aviso que despierta la entrada de cada contacto se guarda con sus mensajes nuevos. Lo repetido ya avisó al
        // guardarse, y si quedó a medias Wolverine lo retoma.
        foreach (var contactId in senders)
        {
            outbox.Publish(new WhatsAppInboundPending(contactId));
        }

        // ADR 0039: el aviso que despierta a quien procesa las respuestas de Flow se guarda con ellas. Un reintento de Meta
        // también avisa: la vuelta procesa todas las pendientes y, si no queda nada, no hace nada.
        if (batch.Messages.Any(message => message.Kind == WhatsAppMessageKind.FlowReply))
        {
            outbox.Publish(new WhatsAppFlowRepliesPending());
        }
        var (applied, ignored, newlyLost) = await ApplyStatusesAsync(batch.Statuses, cancellationToken);
        if (newlyLost.Count > 0)
        {
            await lostReplies.QueueAsync(newlyLost, cancellationToken);
        }

        // Todo lo repetido se saltea y un estado viejo se ignora: siempre termina bien.
        return new WebhookCounts(saved, repeated, applied, ignored);
    }

    private async Task<(int Saved, int Repeated, IReadOnlyCollection<Guid> Senders)> SaveInboundAsync(
        IReadOnlyList<WhatsAppWebhookMessage> inbound,
        CancellationToken cancellationToken)
    {
        if (inbound.Count == 0)
        {
            return (0, 0, []);
        }

        var stored = await messages.ListExistingIdsAsync(
            Distinct(inbound.Select(message => message.WaMessageId)), cancellationToken);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var resolved = new ResolvedContacts();
        var senders = new HashSet<Guid>();
        var saved = 0;

        // Del más viejo al más nuevo: así el contacto queda con el nombre y el número del último mensaje.
        foreach (var message in inbound.OrderBy(message => message.OccurredAtUtc))
        {
            if (stored.Contains(message.WaMessageId) || !seen.Add(message.WaMessageId))
            {
                continue;
            }

            var contact = await ResolveContactAsync(message.From, message.OccurredAtUtc, resolved, cancellationToken);

            var protectedFlowResponse = message.FlowResponseJson is { } responseJson
                ? flowReplies.Protect(message.WaMessageId, contact.Id, responseJson)
                : null;
            var storedMessage = WhatsAppMessage.Inbound(
                contact.Id, message.WaMessageId, message.Kind, message.Body, message.ReplyId, message.OccurredAtUtc, protectedFlowResponse);
            if (message.FlowResponseJson is { } flowJson
                && ArquitecturaBase.Application.Modules.WhatsApp.Configuration.WhatsAppFlowResponseLimits.CountFiles(flowJson) is { } fileCount
                && fileCount > 0)
                storedMessage.MarkFlowFiles(fileCount);
            if (message.Kind == WhatsAppMessageKind.Audio)
                storedMessage.SetAudioDescriptor(message.Audio?.MediaId, message.Audio?.ContentType, message.Audio?.Sha256);
            if (message.Kind == WhatsAppMessageKind.Spreadsheet)
                storedMessage.SetSpreadsheetDescriptor(message.Spreadsheet?.MediaId, message.Spreadsheet?.ContentType,
                    message.Spreadsheet?.Sha256, message.Spreadsheet?.FileName);
            if (message.Kind == WhatsAppMessageKind.ReceivedDocument)
                storedMessage.SetDocumentDescriptor(message.Document?.MediaId, message.Document?.ContentType, message.Document?.Sha256,
                    message.Document?.FileName);
            if (message.Kind == WhatsAppMessageKind.Location && message.Location is { } point)
                storedMessage.RecordLocation(point.Latitude, point.Longitude, point.Address);
            // W3: the first card of a shared contact; the message keeps what it may of it.
            if (message.Kind == WhatsAppMessageKind.Contact && message.SharedContact is { } card)
                storedMessage.RecordContact(card.Name, card.Phones);
            var classification = WhatsAppInboundPolicy.Classify(message.Kind, message.ReplyId);
            storedMessage.Classify(classification.Purpose, classification.EventKind);
            storedMessage.SetInboundSequence(contact.RegisterInboundMessage());
            messages.Add(storedMessage);
            senders.Add(contact.Id);
            saved++;
        }

        return (saved, inbound.Count - saved, senders);
    }

    /// <summary>
    /// Primero por el BSUID y después por el número (sección 6.5 del spec). Un contacto encontrado por el número sirve
    /// si alguno de los dos no tiene BSUID; si los dos tienen y son distintos, es otra persona, o la misma con otro
    /// número, y va a otro contacto.
    /// </summary>
    private async Task<WhatsAppContact> ResolveContactAsync(
        WhatsAppWebhookContact from,
        DateTime occurredAtUtc,
        ResolvedContacts resolved,
        CancellationToken cancellationToken)
    {
        WhatsAppContact? contact = null;

        if (from.UserIdentifier is { } userIdentifier)
        {
            contact = resolved.ByUserIdentifier(userIdentifier)
                ?? await contacts.GetByUserIdentifierAsync(userIdentifier, cancellationToken);
        }

        if (contact is null && from.WaId is { } waId)
        {
            var byNumber = resolved.ByWaId(waId) ?? await contacts.GetLatestByWaIdAsync(waId, cancellationToken);

            if (byNumber is not null && (from.UserIdentifier is null || byNumber.UserIdentifier is null))
            {
                contact = byNumber;
            }
        }

        if (contact is null)
        {
            contact = WhatsAppContact.Create(from.WaId, from.UserIdentifier, from.ProfileName, occurredAtUtc);
            contacts.Add(contact);
        }
        else
        {
            contact.RecordInbound(from.WaId, from.UserIdentifier, from.ProfileName, occurredAtUtc);
        }

        // Uno recién creado no aparece en las consultas hasta que se guarda: el próximo mensaje del mismo lote lo
        // encuentra acá.
        resolved.Remember(contact);

        return contact;
    }

    private async Task<(int Applied, int Ignored, IReadOnlyList<WhatsAppWebhookStatus> Lost)> ApplyStatusesAsync(
        IReadOnlyList<WhatsAppWebhookStatus> statuses,
        CancellationToken cancellationToken)
    {
        if (statuses.Count == 0)
        {
            return (0, 0, []);
        }

        var outbound = (await messages.ListOutboundAsync(
                Distinct(statuses.Select(status => status.WaMessageId)), cancellationToken))
            .ToDictionary(message => message.WaMessageId, StringComparer.Ordinal);
        var applied = 0;
        var receipts = new Dictionary<string, WhatsAppDeliveryReceipt>(StringComparer.Ordinal);
        var lost = new List<WhatsAppWebhookStatus>();

        // El orden no importa: cada mensaje se queda con el estado más nuevo, lleguen como lleguen.
        foreach (var status in statuses)
        {
            if (!receipts.TryGetValue(status.WaMessageId, out var receipt))
            {
                receipt = await messages.GetReceiptAsync(status.WaMessageId, cancellationToken);
                if (receipt is null)
                {
                    receipt = WhatsAppDeliveryReceipt.Create(status.WaMessageId, status.Status, status.OccurredAtUtc, status.ErrorCode);
                    messages.Add(receipt);

                    // O49: sólo cuando se guarda su recibo, así un reintento de Meta no reenvía los formularios otra vez.
                    if (WhatsAppFlowLostReplyPolicy.IsLost(status) && !outbound.ContainsKey(status.WaMessageId))
                    {
                        lost.Add(status);
                    }
                }
                receipts.Add(status.WaMessageId, receipt);
            }
            receipt.Apply(status.Status, status.OccurredAtUtc, status.ErrorCode);
            if (outbound.TryGetValue(status.WaMessageId, out var message)
                && message.ApplyStatus(status.Status, status.OccurredAtUtc, status.ErrorCode))
            {
                applied++;
            }
        }

        return (applied, statuses.Count - applied, lost);
    }

    private static string[] Distinct(IEnumerable<string?> values) =>
        [.. values.OfType<string>().Distinct(StringComparer.Ordinal)];

    // Solo cuántos: ni textos, ni BSUID, ni números.
    [LoggerMessage(
        Level = LogLevel.Information,
        Message = "Received a WhatsApp webhook: {SavedMessages} new messages, {RepeatedMessages} repeated, {AppliedStatuses} statuses applied and {IgnoredStatuses} ignored")]
    private static partial void LogReceived(
        ILogger logger, int savedMessages, int repeatedMessages, int appliedStatuses, int ignoredStatuses);

    private readonly record struct WebhookCounts(int Saved, int Repeated, int Applied, int Ignored);

    /// <summary>Los contactos que ya se resolvieron en este lote, por su BSUID y por su número.</summary>
    private sealed class ResolvedContacts
    {
        private readonly Dictionary<string, WhatsAppContact> _byUserIdentifier = new(StringComparer.Ordinal);
        private readonly Dictionary<string, WhatsAppContact> _byWaId = new(StringComparer.Ordinal);

        public WhatsAppContact? ByUserIdentifier(string userIdentifier) => _byUserIdentifier.GetValueOrDefault(userIdentifier);

        public WhatsAppContact? ByWaId(string waId) => _byWaId.GetValueOrDefault(waId);

        public void Remember(WhatsAppContact contact)
        {
            if (contact.UserIdentifier is { } userIdentifier)
            {
                _byUserIdentifier[userIdentifier] = contact;
            }

            if (contact.WaId is { } waId)
            {
                _byWaId[waId] = contact;
            }
        }
    }
}
