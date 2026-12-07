using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed class WhatsAppWebhookPersistenceTests
{
    private const string Bsuid = "AR.1102953142229032";
    private const string WaId = "5493413654813";

    private static readonly DateTime Now = new(2026, 9, 23, 12, 0, 0, DateTimeKind.Utc);

    private readonly LockLog _locks = new();
    private readonly FakeUnitOfWork _unitOfWork = new();
    private readonly InMemoryWhatsAppContactRepository _contacts;
    private readonly InMemoryWhatsAppMessageRepository _messages;
    private readonly TestFlowReplyProtector _flowReplies = new();
    private readonly FakeMessageOutbox _outbox;

    public WhatsAppWebhookPersistenceTests()
    {
        _outbox = new FakeMessageOutbox(_unitOfWork);
        _locks.InTransaction = () => _unitOfWork.InTransaction;
        _contacts = new InMemoryWhatsAppContactRepository(_locks);
        _messages = new InMemoryWhatsAppMessageRepository(_locks);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_first_message_creates_the_contact_and_stays_pending()
    {
        await HandleAsync(Batch(Text("wamid.1", From(WaId, Bsuid, "Ana Pérez"), "Hola", Now)));

        var contact = Assert.Single(_contacts.Added);
        Assert.Equal(Bsuid, contact.UserIdentifier);
        Assert.Equal(WaId, contact.WaId);
        Assert.Equal("Ana Pérez", contact.ProfileName);
        Assert.Equal(Now, contact.LastInboundAtUtc);

        var message = Assert.Single(_messages.Added);
        Assert.Equal(contact.Id, message.ContactId);
        Assert.Equal(WhatsAppMessageDirection.Inbound, message.Direction);
        Assert.Equal("wamid.1", message.WaMessageId);
        Assert.Equal(WhatsAppMessageKind.Text, message.Kind);
        Assert.Equal("Hola", message.Body);
        Assert.Equal(Now, message.OccurredAtUtc);
        Assert.Null(message.ProcessedAtUtc);
    }

    [Fact]
    public async Task A_button_keeps_its_reply_id()
    {
        var button = new WhatsAppWebhookMessage("wamid.2", From(WaId, Bsuid, "Ana"), WhatsAppMessageKind.ButtonReply, "Crear cuenta", "CREATE_ACCOUNT", Now);

        await HandleAsync(Batch(button));

        var message = Assert.Single(_messages.Added);
        Assert.Equal(WhatsAppMessageKind.ButtonReply, message.Kind);
        Assert.Equal("Crear cuenta", message.Body);
        Assert.Equal("CREATE_ACCOUNT", message.ReplyId);
    }

    // Task 8 of the documents: a received document keeps its caption as the body and Meta's descriptor, with its name normalized once.
    [Fact]
    public async Task A_received_document_keeps_its_caption_and_its_descriptor_and_waits_to_be_downloaded()
    {
        var document = new WhatsAppWebhookMessage("wamid.3", From(WaId, Bsuid, "Ana"), WhatsAppMessageKind.ReceivedDocument, "Cargalo en pagos", null, Now)
            { Document = new("1234", "application/pdf", new string('A', 64), @"C:\pagos\comprobante.pdf") };

        await HandleAsync(Batch(document));

        var message = Assert.Single(_messages.Added);
        Assert.Equal((WhatsAppMessageKind.ReceivedDocument, "Cargalo en pagos", WhatsAppMessagePurpose.Business, WhatsAppDocumentState.Pending),
            (message.Kind, message.Body, message.Purpose, message.DocumentState));
        Assert.Equal(("1234", "application/pdf", new string('a', 64), "comprobante.pdf"),
            (message.DocumentMediaId, message.DocumentContentType, message.DocumentSha256, message.DocumentFileName));
    }

    // W3 (task 22): a shared place keeps its address with its point, and a shared contact the name and the phones of its first card, as a
    // business message without a body; a contact without a card stays a contact without one.
    [Fact]
    public async Task A_shared_place_keeps_its_address_and_a_shared_contact_its_first_card()
    {
        var place = new WhatsAppWebhookMessage("wamid.place", From(WaId, Bsuid, "Ana"), WhatsAppMessageKind.Location, null, null, Now)
            { Location = new(-32.947102m, -60.638955m, " Bv. Oroño 1234, Rosario ") };
        var contact = new WhatsAppWebhookMessage("wamid.contact", From(WaId, Bsuid, "Ana"), WhatsAppMessageKind.Contact, null, null, Now.AddSeconds(1))
            { SharedContact = new("Bruno Díaz", ["+54 351 555-0000", "  "]) };
        var cardless = new WhatsAppWebhookMessage("wamid.cardless", From(WaId, Bsuid, "Ana"), WhatsAppMessageKind.Contact, null, null, Now.AddSeconds(2));

        await HandleAsync(Batch(place, contact, cardless));

        var stored = _messages.Added.ToDictionary(message => message.WaMessageId);
        Assert.Equal((-32.947102m, -60.638955m, "Bv. Oroño 1234, Rosario"),
            (stored["wamid.place"].Latitude, stored["wamid.place"].Longitude, stored["wamid.place"].LocationAddress));
        Assert.Equal((WhatsAppMessageKind.Contact, WhatsAppMessagePurpose.Business, (string?)null, "Bruno Díaz"),
            (stored["wamid.contact"].Kind, stored["wamid.contact"].Purpose, stored["wamid.contact"].Body, stored["wamid.contact"].ContactName));
        Assert.Equal(["+54 351 555-0000"], System.Text.Json.JsonSerializer.Deserialize<string[]>(stored["wamid.contact"].ContactPhonesJson ?? "null") ?? []);
        Assert.Equal((WhatsAppMessageKind.Contact, (string?)null, (string?)null),
            (stored["wamid.cardless"].Kind, stored["wamid.cardless"].ContactName, stored["wamid.cardless"].ContactPhonesJson));
    }

    [Fact]
    public void A_shared_place_or_contact_never_prints_what_the_person_shared()
    {
        var printed = new WhatsAppWebhookLocation(-32.947102m, -60.638955m, "Bv. Oroño 1234") + " "
            + new WhatsAppWebhookSharedContact("Bruno Díaz", ["+54 351 555-0000"]);

        Assert.DoesNotContain("Oroño", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("Bruno", printed, StringComparison.Ordinal);
        Assert.DoesNotContain("555", printed, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_flow_reply_is_protected_before_the_message_is_saved()
    {
        const string responseJson = "{\"flow_token\":\"token\",\"field_0123456789abcdef0123456789abcdef\":\"private\"}";
        await HandleAsync(Batch(new WhatsAppWebhookMessage("wamid.flow", From(WaId, Bsuid, "Ana"),
            WhatsAppMessageKind.FlowReply, null, null, Now, responseJson)));

        var message = Assert.Single(_messages.Added);
        Assert.Equal(WhatsAppMessageKind.FlowReply, message.Kind);
        Assert.Null(message.Body);
        Assert.Null(message.ReplyId);
        Assert.Equal("wamid.flow", _flowReplies.LastMessageId);
        Assert.Equal(message.ContactId, _flowReplies.LastContactId);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(responseJson), message.ProtectedFlowResponse);
    }

    // ADR 0039: el aviso que despierta a quien procesa las respuestas se guarda con ellas, en la misma unidad de trabajo.
    [Fact]
    public async Task A_batch_with_a_flow_reply_publishes_its_notice_in_the_same_unit_of_work()
    {
        await HandleAsync(Batch(new WhatsAppWebhookMessage("wamid.flow-notice", From(WaId, Bsuid, "Ana"),
            WhatsAppMessageKind.FlowReply, null, null, Now, "{\"flow_token\":\"token\"}")));

        Assert.Single(_outbox.Published.OfType<WhatsAppFlowRepliesPending>());
        Assert.Equal(1, _unitOfWork.Transactions);
    }

    [Fact]
    public async Task A_batch_without_flow_replies_publishes_no_flow_notice()
    {
        await HandleAsync(Batch(Text("wamid.text-notice", From(WaId, Bsuid, "Ana"), "hola", Now)));

        Assert.Empty(_outbox.Published.OfType<WhatsAppFlowRepliesPending>());
    }

    // ADR 0039 (MW2b): el aviso que despierta la entrada de cada contacto se guarda con sus mensajes, en la misma unidad de
    // trabajo: uno por contacto, aunque traiga varios mensajes.
    [Fact]
    public async Task Saved_messages_publish_one_inbound_notice_per_contact_in_the_same_unit_of_work()
    {
        await HandleAsync(Batch(
            Text("wamid.ana-1", From(WaId, Bsuid, "Ana"), "hola", Now),
            Text("wamid.ana-2", From(WaId, Bsuid, "Ana"), "¿estás?", Now.AddSeconds(1)),
            Text("wamid.luis", From("5493415550000", "AR.2203064253330143", "Luis"), "buenas", Now)));

        Assert.Equal(
            _contacts.Added.Select(contact => contact.Id).Order(),
            _outbox.Published.OfType<WhatsAppInboundPending>().Select(notice => notice.ContactId).Order());
        Assert.Equal(1, _unitOfWork.Transactions);
    }

    // Un reintento de Meta de un mensaje ya guardado no avisa otra vez: el aviso se guardó con el mensaje y Wolverine lo retoma.
    [Fact]
    public async Task A_repeated_message_publishes_no_inbound_notice()
    {
        var contact = WhatsAppContact.Create(WaId, Bsuid, "Ana", Now);
        _contacts.Contacts.Add(contact);
        _messages.Messages.Add(WhatsAppMessage.Inbound(contact.Id, "wamid.once", WhatsAppMessageKind.Text, "hola", null, Now));

        await HandleAsync(Batch(Text("wamid.once", From(WaId, Bsuid, "Ana"), "hola", Now)));

        Assert.Empty(_outbox.Published.OfType<WhatsAppInboundPending>());
    }

    [Theory]
    [InlineData("{\"field_choices\":[]}", null)]
    [InlineData("{\"field_choices\":[\"019a0000-0000-7000-8000-000000000001\"]}", null)]
    [InlineData("{\"field_photo\":[{},{}]}", 2)]
    [InlineData("{\"field_choices\":[],\"field_photo\":[{}]}", 1)]
    public async Task Only_nonempty_media_object_arrays_mark_a_flow_reply_as_downloading(string responseJson, int? expectedFiles)
    {
        await HandleAsync(Batch(new WhatsAppWebhookMessage("wamid.flow-file-progress", From(WaId, Bsuid, "Ana"),
            WhatsAppMessageKind.FlowReply, null, null, Now, responseJson)));

        var message = Assert.Single(_messages.Added);
        Assert.Equal(expectedFiles.HasValue, message.HasFlowFiles);
        Assert.Equal(expectedFiles, message.FlowFileCount);
        Assert.Null(message.ProcessedAtUtc);
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(responseJson), message.ProtectedFlowResponse);
    }

    /// <summary>Meta reintenta un webhook que no recibió su 200: el mensaje que ya está guardado no se toca.</summary>
    [Fact]
    public async Task A_message_already_stored_is_a_retry_and_changes_nothing()
    {
        var contact = WhatsAppContact.Create(WaId, Bsuid, "Ana", Now);
        _contacts.Contacts.Add(contact);
        _messages.Messages.Add(WhatsAppMessage.Inbound(contact.Id, "wamid.1", WhatsAppMessageKind.Text, "Hola", null, Now));

        await HandleAsync(Batch(Text("wamid.1", From(WaId, Bsuid, "Ana Pérez"), "Hola", Now.AddMinutes(5))));

        Assert.Empty(_messages.Added);
        Assert.Empty(_contacts.Added);
        Assert.Equal("Ana", contact.ProfileName);
        Assert.Equal(Now, contact.LastInboundAtUtc);
    }

    [Fact]
    public async Task The_same_message_twice_in_one_webhook_is_saved_once()
    {
        var hola = Text("wamid.1", From(WaId, Bsuid, "Ana"), "Hola", Now);

        await HandleAsync(Batch(hola, hola));

        Assert.Single(_messages.Added);
        Assert.Single(_contacts.Added);
    }

    [Fact]
    public async Task Two_messages_of_a_new_person_in_one_webhook_create_a_single_contact()
    {
        await HandleAsync(Batch(
            Text("wamid.1", From(WaId, Bsuid, "Ana"), "Hola", Now),
            Text("wamid.2", From(WaId, Bsuid, "Ana"), "¿Hay alguien?", Now.AddSeconds(3))));

        var contact = Assert.Single(_contacts.Added);
        Assert.Equal(2, _messages.Added.Count);
        Assert.All(_messages.Added, message => Assert.Equal(contact.Id, message.ContactId));
        Assert.Equal(Now.AddSeconds(3), contact.LastInboundAtUtc);
    }

    [Fact]
    public async Task A_returning_person_is_found_by_the_bsuid_and_updated()
    {
        var contact = WhatsAppContact.Create(WaId, Bsuid, "Ana", Now);
        _contacts.Contacts.Add(contact);

        await HandleAsync(Batch(Text("wamid.2", From("5493415550000", Bsuid, "Ana Pérez"), "Hola de nuevo", Now.AddDays(1))));

        Assert.Empty(_contacts.Added);
        Assert.Equal("5493415550000", contact.WaId);
        Assert.Equal("Ana Pérez", contact.ProfileName);
        Assert.Equal(Now.AddDays(1), contact.LastInboundAtUtc);
        Assert.Equal(contact.Id, Assert.Single(_messages.Added).ContactId);
    }

    [Fact]
    public async Task A_person_known_only_by_the_number_is_found_by_it_and_adopts_the_bsuid()
    {
        var contact = WhatsAppContact.Create(WaId, userIdentifier: null, "Ana", Now);
        _contacts.Contacts.Add(contact);

        await HandleAsync(Batch(Text("wamid.2", From(WaId, Bsuid, "Ana"), "Hola", Now.AddMinutes(1))));

        Assert.Empty(_contacts.Added);
        Assert.Equal(Bsuid, contact.UserIdentifier);
    }

    [Fact]
    public async Task A_message_without_bsuid_finds_the_contact_by_the_number()
    {
        var contact = WhatsAppContact.Create(WaId, Bsuid, "Ana", Now);
        _contacts.Contacts.Add(contact);

        await HandleAsync(Batch(Text("wamid.2", From(WaId, userIdentifier: null, "Ana"), "Hola", Now.AddMinutes(1))));

        Assert.Empty(_contacts.Added);
        Assert.Equal(contact.Id, Assert.Single(_messages.Added).ContactId);
    }

    /// <summary>Otro BSUID con el mismo número es otra persona, o la misma con otro número: es otro contacto (spec 6.5).</summary>
    [Fact]
    public async Task Another_bsuid_with_the_same_number_is_another_contact()
    {
        var previous = WhatsAppContact.Create(WaId, Bsuid, "Ana", Now);
        _contacts.Contacts.Add(previous);

        await HandleAsync(Batch(Text("wamid.2", From(WaId, "AR.999", "Beto"), "Hola", Now.AddMinutes(1))));

        var contact = Assert.Single(_contacts.Added);
        Assert.Equal("AR.999", contact.UserIdentifier);
        Assert.Equal("Beto", contact.ProfileName);
        Assert.Equal(Bsuid, previous.UserIdentifier);
        Assert.Equal("Ana", previous.ProfileName);
    }

    [Fact]
    public async Task A_status_updates_the_outbound_message_only_when_it_is_newer()
    {
        var outbound = Outbound("wamid.out");

        await HandleAsync(Batch(
            Status("wamid.out", WhatsAppMessageStatus.Read, Now.AddSeconds(9)),
            Status("wamid.out", WhatsAppMessageStatus.Delivered, Now.AddSeconds(5))));

        Assert.Equal(WhatsAppMessageStatus.Read, outbound.Status);
        Assert.Equal(Now.AddSeconds(9), outbound.StatusAtUtc);
    }

    [Fact]
    public async Task A_failure_keeps_the_error_code()
    {
        var outbound = Outbound("wamid.out");

        await HandleAsync(Batch(Status("wamid.out", WhatsAppMessageStatus.Failed, Now, errorCode: 131026)));

        Assert.Equal(WhatsAppMessageStatus.Failed, outbound.Status);
        Assert.Equal(131026, outbound.ErrorCode);
    }

    [Fact]
    public async Task A_status_of_a_message_that_is_not_stored_is_ignored()
    {
        await HandleAsync(Batch(Status("wamid.unknown", WhatsAppMessageStatus.Delivered, Now)));

        Assert.Empty(_messages.Added);
    }

    /// <summary>Un aviso de estado con el id de un mensaje entrante no tiene sentido: se ignora sin romper el resto.</summary>
    [Fact]
    public async Task A_status_with_the_id_of_an_inbound_message_is_ignored()
    {
        var contact = WhatsAppContact.Create(WaId, Bsuid, "Ana", Now);
        var inbound = WhatsAppMessage.Inbound(contact.Id, "wamid.in", WhatsAppMessageKind.Text, "Hola", null, Now);
        _messages.Messages.Add(inbound);

        await HandleAsync(Batch(Status("wamid.in", WhatsAppMessageStatus.Read, Now)));

        Assert.Null(inbound.Status);
    }

    /// <summary>
    /// Los locks se toman antes de mirar nada: por cada persona, su BSUID y su número, y por cada aviso de estado, su
    /// mensaje. Primero los de los contactos y después los de los mensajes, siempre en ese orden.
    /// </summary>
    [Fact]
    public async Task Locks_every_contact_and_every_status_before_looking_at_anything()
    {
        await HandleAsync(new WhatsAppWebhookBatch(
            [
                Text("wamid.1", From(WaId, Bsuid, "Ana"), "Hola", Now),
                Text("wamid.2", From("5493415550000", userIdentifier: null, "Beto"), "Hola", Now),
                Text("wamid.3", From(waId: null, "AR.777", "Caro"), "Hola", Now),
            ],
            [Status("wamid.out", WhatsAppMessageStatus.Sent, Now)]));

        // El orden entre las claves de cada grupo lo pone el repositorio, que las ordena antes de tomarlas (lo prueba
        // WhatsAppLockOrderTests, contra Postgres).
        Assert.Equal(
            ["message:wamid.out", "user:AR.1102953142229032", "user:AR.777", "wa:5493413654813", "wa:5493415550000"],
            _locks.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("message:wamid.out", _locks.Keys[^1]);

        // Y todos antes de la primera lectura: si el segundo de dos webhooks simultáneos mirara antes de esperar su
        // turno, no vería lo que guardó el primero y chocaría con el índice único.
        var firstRead = _locks.Events.FindIndex(LockLog.IsRead);
        var lastLock = _locks.Events.FindLastIndex(entry => !LockLog.IsRead(entry));
        Assert.True(firstRead >= 0, "The handler did not read anything.");
        Assert.True(lastLock < firstRead, "The handler read before taking every lock: " + string.Join(", ", _locks.Events));
    }

    /// <summary>
    /// O49: una respuesta que Meta no pudo entregar llega sólo como un estado "failed" con 131052 de un mensaje que no es nuestro,
    /// con el número o el BSUID de quien la mandó. Como sus formularios abiertos se reenvían en la misma transacción, su persona se
    /// bloquea con los demás contactos, antes de los mensajes; otro error no bloquea a nadie más. El recibo queda como huella.
    /// </summary>
    [Fact]
    public async Task A_reply_meta_could_not_deliver_locks_its_person_with_the_contacts_and_keeps_its_receipt()
    {
        await HandleAsync(Batch(
            new WhatsAppWebhookStatus("wamid.lost", WhatsAppMessageStatus.Failed, Now, 131052, WaId, Bsuid),
            new WhatsAppWebhookStatus("wamid.out", WhatsAppMessageStatus.Failed, Now, 131026, "5493415550000", "AR.777")));

        Assert.Equal(["user:" + Bsuid, "wa:" + WaId, "message:wamid.lost", "message:wamid.out"], _locks.Keys);
        var firstRead = _locks.Events.FindIndex(LockLog.IsRead);
        Assert.True(firstRead > _locks.Events.FindLastIndex(entry => !LockLog.IsRead(entry)), string.Join(", ", _locks.Events));
        var receipt = await _messages.GetReceiptAsync("wamid.lost", Ct);
        Assert.Equal((WhatsAppMessageStatus.Failed, 131052), (receipt!.Status, receipt.ErrorCode));
        Assert.Empty(_contacts.Added);
    }

    [Fact]
    public async Task An_empty_webhook_takes_no_locks_and_opens_no_transaction()
    {
        await HandleAsync(WhatsAppWebhookBatch.Empty);

        Assert.Empty(_locks.Keys);
        Assert.Equal(0, _unitOfWork.Transactions);
    }

    [Fact]
    public async Task A_batch_is_saved_in_its_own_transaction()
    {
        await HandleAsync(Batch(Text("wamid.1", From(WaId, Bsuid, "Ana"), "Hola", Now)));

        Assert.Equal(1, _unitOfWork.Transactions);
        Assert.Equal(1, _unitOfWork.Commits);
        Assert.Equal(CommitPolicy.OnSuccess, _unitOfWork.LastPolicy);
    }

    [Fact]
    public void The_batch_never_prints_what_the_webhook_brought()
    {
        var batch = Batch(Text("wamid.1", From(WaId, Bsuid, "Ana"), "mi secreto", Now));

        var printed = batch.ToString();

        Assert.DoesNotContain("mi secreto", printed, StringComparison.Ordinal);
        Assert.DoesNotContain(Bsuid, printed, StringComparison.Ordinal);
        Assert.DoesNotContain(WaId, printed, StringComparison.Ordinal);
    }

    // Nobody here has an open send: the lost reply policy looks for its person among the contacts and stops there, before the
    // conversations, the sends and the reservation, which PostgreSQL proves (WhatsAppLostReplyIntegrationTests).
    private Task HandleAsync(WhatsAppWebhookBatch batch) =>
        new WhatsAppWebhookPersistence(_contacts, _messages, _flowReplies, _unitOfWork,
                new WhatsAppFlowLostReplyPolicy(_contacts, null!, null!, null!, TimeProvider.System, NullLogger<WhatsAppFlowLostReplyPolicy>.Instance),
                _outbox, NullLogger<WhatsAppWebhookPersistence>.Instance)
            .PersistAsync(batch, Ct);

    private WhatsAppMessage Outbound(string waMessageId)
    {
        var message = WhatsAppMessage.Outbound(contactId: null, waMessageId, WhatsAppMessageKind.Text, "Listo.", Now.AddSeconds(-1));
        _messages.Messages.Add(message);

        return message;
    }

    private static WhatsAppWebhookBatch Batch(params WhatsAppWebhookMessage[] messages) => new(messages, []);

    private static WhatsAppWebhookBatch Batch(params WhatsAppWebhookStatus[] statuses) => new([], statuses);

    private static WhatsAppWebhookContact From(string? waId, string? userIdentifier, string? profileName) =>
        new(waId, userIdentifier, profileName);

    private static WhatsAppWebhookMessage Text(string waMessageId, WhatsAppWebhookContact from, string body, DateTime occurredAtUtc) =>
        new(waMessageId, from, WhatsAppMessageKind.Text, body, ReplyId: null, occurredAtUtc);

    private static WhatsAppWebhookStatus Status(string waMessageId, WhatsAppMessageStatus status, DateTime occurredAtUtc, int? errorCode = null) =>
        new(waMessageId, status, occurredAtUtc, errorCode);

    private sealed class TestFlowReplyProtector : IWhatsAppFlowReplyProtector
    {
        public string? LastMessageId { get; private set; }
        public Guid? LastContactId { get; private set; }

        public byte[] Protect(string waMessageId, Guid contactId, string responseJson)
        {
            LastMessageId = waMessageId;
            LastContactId = contactId;
            return System.Text.Encoding.UTF8.GetBytes(responseJson);
        }

        public string Read(string waMessageId, Guid contactId, byte[] protectedResponse) =>
            System.Text.Encoding.UTF8.GetString(protectedResponse);
    }
}
