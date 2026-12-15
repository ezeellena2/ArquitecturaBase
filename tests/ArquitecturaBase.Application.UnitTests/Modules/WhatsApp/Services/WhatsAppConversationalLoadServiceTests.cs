using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Files;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, rule 4: confirming a load in steps. The coordinator never saves: it repeats first the capture of a load being confirmed with
/// the same receipt, captures between the state service's two units of work and, when the version is no longer conversed, asks the
/// owner which one is (CC-D10). A failure of the capture is counted; past the cap, the confirmation gives up.
/// </summary>
public sealed class WhatsAppConversationalLoadServiceTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 18, 0, 0, DateTimeKind.Utc);
    private static readonly Guid ContactId = Guid.Parse("0193a5c2-0000-7000-8000-000000000365");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_load_found_confirming_repeats_its_capture_with_the_same_receipt_before_any_tap()
    {
        var host = new Host();
        var confirming = Host.Capture();
        host.Loads.Confirming = confirming;
        host.Reader.LoadTap = new(Guid.NewGuid(), "wamid.later", "FORM_CONVERSATION:x", Now);

        var result = await host.Service.ProcessTapAsync(ContactId, Ct);

        Assert.True(result is { IsSuccess: true, Value: true });
        var capture = Assert.Single(host.Sink.Captures);
        Assert.Equal((confirming.ReceiptId, confirming.DefinitionId, confirming.VersionId, confirming.ActorUserId, confirming.SubmittedAtUtc),
            (capture.SourceReceiptId, capture.DefinitionId, capture.VersionId, capture.ActorUserId, capture.SubmittedAtUtc));
        Assert.Equal("en", capture.PresentationCulture);
        Assert.Equal("Persiana", capture.Answers["motivo"]);
        Assert.Empty(host.State.Attended);
        var completed = Assert.Single(host.State.Completed);
        Assert.Equal((confirming.LoadId, confirming.ReceiptId, "Completed"), (completed.LoadId, completed.ReceiptId, completed.Capture!.State));
    }

    [Fact]
    public async Task Confirm_takes_the_receipt_in_one_step_captures_outside_and_completes_in_another()
    {
        var host = new Host();
        var tap = new WhatsAppAssistantChoiceRow(Guid.NewGuid(), "wamid.confirm", "FORM_CONVERSATION:x", Now);
        host.Reader.LoadTap = tap;
        host.State.NextCapture = Host.Capture();

        var result = await host.Service.ProcessTapAsync(ContactId, Ct);

        Assert.True(result is { IsSuccess: true, Value: true });
        Assert.Equal(tap, Assert.Single(host.State.Attended));
        Assert.Single(host.Sink.Captures);
        Assert.Equal(new[] { "attend", "capture", "complete" }, host.Steps);
    }

    [Fact]
    public async Task A_tap_resolved_in_its_step_reaches_no_owner()
    {
        var host = new Host();
        host.Reader.LoadTap = new(Guid.NewGuid(), "wamid.cancel", "FORM_CONVERSATION:x", Now);

        var result = await host.Service.ProcessTapAsync(ContactId, Ct);

        Assert.True(result is { IsSuccess: true, Value: true });
        Assert.Empty(host.Sink.Captures);
        Assert.Empty(host.State.Completed);
    }

    [Fact]
    public async Task Without_a_tap_nor_a_load_confirming_nothing_is_attended()
    {
        var host = new Host();

        var result = await host.Service.ProcessTapAsync(ContactId, Ct);

        Assert.True(result is { IsSuccess: true, Value: false });
        Assert.Empty(host.Steps);
    }

    [Fact]
    public async Task A_version_no_longer_conversed_asks_the_owner_for_the_one_conversed_now_with_the_load()
    {
        var host = new Host();
        var confirming = Host.Capture();
        host.Loads.Confirming = confirming;
        host.Sink.Next = new("Rejected", null, null, WhatsAppConversationalLoadService.ConversationUnavailableCode);
        host.Sink.Move = new(Guid.NewGuid(), new Dictionary<string, string> { ["motivo"] = "Persiana" }, new Dictionary<Guid, string>());

        await host.Service.ProcessTapAsync(ContactId, Ct);

        var asked = Assert.Single(host.Sink.MoveRequests);
        Assert.Equal((confirming.DefinitionId, confirming.VersionId), (asked.DefinitionId, asked.VersionId));
        Assert.Equal("Persiana", asked.Answers["motivo"]);
        Assert.Same(host.Sink.Move, Assert.Single(host.State.Completed).Move);
    }

    [Fact]
    public async Task Another_rejection_goes_back_without_asking_for_another_version()
    {
        var host = new Host();
        host.Loads.Confirming = Host.Capture();
        host.Sink.Next = new("Rejected", null, null, "Forms.Record.AuthorizationChanged");

        await host.Service.ProcessTapAsync(ContactId, Ct);

        Assert.Empty(host.Sink.MoveRequests);
        var completed = Assert.Single(host.State.Completed);
        Assert.Equal("Forms.Record.AuthorizationChanged", completed.Capture!.ErrorCode);
        Assert.Null(completed.Move);
    }

    [Fact]
    public async Task A_tap_whose_load_another_round_is_confirming_is_left_to_that_round()
    {
        var host = new Host();
        host.Reader.LoadTap = new(Guid.NewGuid(), "wamid.again", "FORM_CONVERSATION:x", Now);
        host.State.Response = WhatsAppConversationalLoadTapResponse.InFlight;

        var result = await host.Service.ProcessTapAsync(ContactId, Ct);

        Assert.True(result is { IsSuccess: true, Value: false });
        Assert.Empty(host.Sink.Captures);
    }

    [Fact]
    public async Task The_sealed_files_go_with_the_bytes_of_each_copy_kept_and_a_copy_that_went_goes_without_them()
    {
        var host = new Host();
        var kept = host.Document("whatsapp/documents/kept.jpg", retained: true);
        var gone = host.Document("whatsapp/documents/gone.pdf", retained: false);
        await host.Store.WriteAsync("whatsapp/documents/kept.jpg", new MemoryStream([1, 2, 3]), "image/jpeg", Ct);
        var field = Guid.NewGuid();
        host.Loads.Confirming = Host.Capture([Host.Sealed(field, 0, kept, "photo", "whatsapp/documents/kept.jpg", "image/jpeg"),
            Host.Sealed(field, 1, gone, "document", "whatsapp/documents/gone.pdf", "application/pdf")]);

        await host.Service.ProcessTapAsync(ContactId, Ct);

        // The owner answers a receipt it saved without reading any file: what it compares is sealed, never read again from the chat.
        var files = Assert.Single(host.Sink.Captures).Files!;
        Assert.Equal((field, "photo", "whatsapp/documents/kept.jpg", "image/jpeg", new string('b', 64)),
            (files[0].FieldId, files[0].Type, files[0].SourceId, files[0].ContentType, files[0].Sha256));
        Assert.Equal(new byte[] { 1, 2, 3 }, files[0].Content);
        Assert.Equal(("whatsapp/documents/gone.pdf", "application/pdf", "sello.pdf"), (files[1].SourceId, files[1].ContentType, files[1].Name));
        Assert.Null(files[1].Content);
        Assert.Single(host.State.Completed);
    }

    [Fact]
    public async Task A_failed_capture_is_counted_and_stops_the_round_until_the_confirmation_gives_up()
    {
        var host = new Host();
        var confirming = Host.Capture();
        host.Loads.Confirming = confirming;
        host.Sink.Failure = new HttpRequestException("owner down");

        await Assert.ThrowsAsync<HttpRequestException>(() => host.Service.ProcessTapAsync(ContactId, Ct));
        Assert.Equal((confirming.LoadId, confirming.ReceiptId), Assert.Single(host.State.Failures));

        host.State.GivesUp = true;
        var result = await host.Service.ProcessTapAsync(ContactId, Ct);

        Assert.True(result is { IsSuccess: true, Value: true });
        Assert.Equal(2, host.State.Failures.Count);
        Assert.Empty(host.State.Completed);
    }

    private sealed class Host
    {
        public List<string> Steps { get; } = [];
        public FakeWhatsAppAssistantReader Reader { get; } = new();
        public LoadReader Loads { get; } = new();
        public StateService State { get; }
        public Sink Sink { get; }
        public Documents DocumentRows { get; } = new();
        public MemoryPrivateFileStore Store { get; } = new();
        public WhatsAppConversationalLoadService Service { get; }

        public Host()
        {
            State = new(this);
            Sink = new(this);
            var clock = new FakeTimeProvider(new DateTimeOffset(Now));
            // Without a load in course the owner is never asked what a moved load is (CC-D10).
            Service = new(Reader, Loads, State, Sink, new WhatsAppConversationalLoadFilePolicy(DocumentRows, new FakeWhatsAppSettings(), Store, clock),
                new WhatsAppConversationalLoadReadingPolicy(null!, null!), NullLogger<WhatsAppConversationalLoadService>.Instance);
        }

        public static WhatsAppConversationalLoadCaptureRow Capture(IReadOnlyList<WhatsAppConversationalLoadSealedFile>? files = null) =>
            new(Guid.NewGuid(), ContactId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), "en", Now.AddMinutes(-5),
                new Dictionary<string, string> { ["motivo"] = "Persiana" }, files ?? []);

        public static WhatsAppConversationalLoadSealedFile Sealed(Guid fieldId, int position, Guid messageId, string type, string key, string contentType) =>
            new(fieldId, position, messageId, type, key, contentType == "application/pdf" ? "sello.pdf" : "foto.jpg", contentType, new string('b', 64));

        public Guid Document(string key, bool retained, Guid? id = null)
        {
            var messageId = id ?? Guid.NewGuid();
            DocumentRows.Rows[messageId] = new() { MessageId = messageId, ContactId = ContactId, OccurredAtUtc = Now.AddHours(-1), StorageKey = key,
                CopySha256 = new string('a', 64), ContentType = key.EndsWith(".jpg", StringComparison.Ordinal) ? "image/jpeg" : "application/pdf",
                FileName = key.EndsWith(".pdf", StringComparison.Ordinal) ? "comprobante.pdf" : null };
            if (retained) DocumentRows.Retained.Add(messageId);
            return messageId;
        }
    }

    private sealed class LoadReader : IWhatsAppConversationalLoadReader
    {
        public WhatsAppConversationalLoadCaptureRow? Confirming { get; set; }

        // Step 3 takes it out of «confirmando»: a second read finds nothing to repeat.
        public Task<WhatsAppConversationalLoadCaptureRow?> FindConfirmingAsync(Guid contactId, CancellationToken cancellationToken) =>
            Task.FromResult(Confirming);

        public Task<IReadOnlyList<Guid>> ListConfirmingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> ListExpiredContactsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StateService(Host host) : IWhatsAppConversationalLoadStateService
    {
        public List<WhatsAppAssistantChoiceRow> Attended { get; } = [];
        public List<WhatsAppConversationalLoadOutcome> Completed { get; } = [];
        public List<(Guid LoadId, Guid ReceiptId)> Failures { get; } = [];
        public WhatsAppConversationalLoadCaptureRow? NextCapture { get; set; }
        public WhatsAppConversationalLoadTapResponse? Response { get; set; }
        public bool GivesUp { get; set; }

        // Step 1 takes the receipt: the load is «confirmando», as the reader finds it next.
        public Task<Result<WhatsAppConversationalLoadTapResponse>> AttendTapAsync(Guid contactId, WhatsAppAssistantChoiceRow tap, CancellationToken cancellationToken)
        {
            host.Steps.Add("attend");
            Attended.Add(tap);
            host.Loads.Confirming = NextCapture;
            return Task.FromResult(Result.Success(Response ?? (NextCapture is null
                ? WhatsAppConversationalLoadTapResponse.Answered : WhatsAppConversationalLoadTapResponse.Confirming)));
        }

        public Task<Result<bool>> RegisterFailureAsync(Guid contactId, Guid loadId, Guid receiptId, CancellationToken cancellationToken)
        {
            Failures.Add((loadId, receiptId));
            if (GivesUp) host.Loads.Confirming = null;
            return Task.FromResult(Result.Success(GivesUp));
        }

        public Task<Result> CompleteAsync(Guid contactId, WhatsAppConversationalLoadOutcome outcome, CancellationToken cancellationToken)
        {
            host.Steps.Add("complete");
            Completed.Add(outcome);
            host.Loads.Confirming = null;
            return Task.FromResult(Result.Success());
        }
    }

    private sealed class Sink(Host host) : IStructuredRecordSink
    {
        public List<StructuredRecordCaptureRequest> Captures { get; } = [];
        public List<(Guid DefinitionId, Guid VersionId, IReadOnlyDictionary<string, string> Answers)> MoveRequests { get; } = [];
        public StructuredRecordCaptureResponse? Next { get; set; }
        public StructuredConversationVersionMove? Move { get; set; }
        public Exception? Failure { get; set; }

        public Task<StructuredRecordCaptureResponse> CaptureConversationAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken)
        {
            host.Steps.Add("capture");
            Captures.Add(request);
            if (Failure is not null) throw Failure;
            return Task.FromResult(Next ?? new StructuredRecordCaptureResponse("Completed", Guid.NewGuid(), 7, null));
        }

        public Task<StructuredConversationVersionMove?> FindConversationMoveAsync(Guid definitionId, Guid versionId, IReadOnlyDictionary<string, string> answers,
            IReadOnlyCollection<Guid> fileFieldIds, CancellationToken cancellationToken)
        {
            MoveRequests.Add((definitionId, versionId, answers));
            return Task.FromResult(Move);
        }

        public Task<StructuredRecordCaptureResponse> CaptureAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<StructuredRecordCaptureResponse?> FindExistingReceiptAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class Documents : IWhatsAppReceivedDocumentReader
    {
        public Dictionary<Guid, WhatsAppReceivedDocumentSourceRow> Rows { get; } = [];
        public HashSet<Guid> Retained { get; } = [];

        public Task<WhatsAppReceivedDocumentSourceRow?> FindAsync(Guid contactId, Guid messageId, CancellationToken ct) =>
            Task.FromResult(Rows.GetValueOrDefault(messageId));

        public Task<IReadOnlyList<Guid>> ListRetainedMessageIdsAsync(IReadOnlyCollection<Guid> messageIds, DateTime cutoffUtc, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<Guid>>([.. messageIds.Where(Retained.Contains)]);

        public Task<IReadOnlyList<Guid>> ListPendingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, DateTime nowUtc, CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<DateTime?> FindNextAttemptAtAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();

        public Task<WhatsAppReceivedDocumentSourceRow?> FindPendingAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();

        public Task<WhatsAppReceivedDocumentSourceRow?> FindByRequestAsync(Guid contactId, Guid requestId, CancellationToken ct) => throw new NotSupportedException();
    }
}
