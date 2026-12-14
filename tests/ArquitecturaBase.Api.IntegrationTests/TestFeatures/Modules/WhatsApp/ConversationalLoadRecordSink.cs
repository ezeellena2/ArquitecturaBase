using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

/// <summary>
/// AB-338: a neutral owner of the captures loaded conversing, as the owner's receipt behaves: it keeps what it saved, and a rejection
/// only by a fixed validation (task 9c; a lost permission is not kept, F8), and answers the same to a retry before reading any file;
/// otherwise a file without its bytes is rejected at its question. It can fail (a restart between the steps) and say that the version is no longer conversed, with the version
/// that is (CC-D10). It never imports BusinessForms (ModuleBoundaryTests): the real owner is proved by its own tests.
/// </summary>
internal sealed class ConversationalLoadRecordSink : IStructuredRecordSink
{
    private readonly Dictionary<Guid, StructuredRecordCaptureResponse> answered = [];
    private long number = 40;
    public List<StructuredRecordCaptureRequest> Captures { get; } = [];
    public Queue<StructuredRecordCaptureResponse> Next { get; } = new();
    public bool FailOnce { get; set; }
    public int Failures { get; set; }
    /// <summary>The owner saves, and the channel fails before its step 3: a restart after the capture.</summary>
    public bool FailAfterSaveOnce { get; set; }
    public StructuredConversationVersionMove? Move { get; set; }
    public int MoveRequests { get; private set; }

    public Task<StructuredRecordCaptureResponse> CaptureConversationAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken)
    {
        Captures.Add(request);
        if (FailOnce || Failures > 0)
        {
            FailOnce = false;
            Failures = Math.Max(0, Failures - 1);
            throw new InvalidOperationException("Fictitious restart while the owner captured.");
        }
        if (answered.TryGetValue(request.SourceReceiptId, out var saved)) return Task.FromResult(saved);
        if (request.Files?.FirstOrDefault(file => file.Content is null) is { } missing)
            return Task.FromResult(new StructuredRecordCaptureResponse("Rejected", null, null, "Files.Content.InvalidMetadata", missing.FieldId));
        var response = Next.TryDequeue(out var scripted) ? scripted : new("Completed", Guid.NewGuid(), Interlocked.Increment(ref number), null);
        if (response.State == "Completed" || response.FixedValidation == true) answered[request.SourceReceiptId] = response;
        if (FailAfterSaveOnce)
        {
            FailAfterSaveOnce = false;
            throw new InvalidOperationException("Fictitious restart after the owner saved.");
        }
        return Task.FromResult(response);
    }

    public Task<StructuredConversationVersionMove?> FindConversationMoveAsync(Guid definitionId, Guid versionId, IReadOnlyDictionary<string, string> answers,
        IReadOnlyCollection<Guid> fileFieldIds, CancellationToken cancellationToken)
    {
        MoveRequests++;
        return Task.FromResult(Move);
    }

    public Task<StructuredRecordCaptureResponse> CaptureAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<StructuredRecordCaptureResponse?> FindExistingReceiptAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<StructuredRecordCaptureResponse?>(null);
}
