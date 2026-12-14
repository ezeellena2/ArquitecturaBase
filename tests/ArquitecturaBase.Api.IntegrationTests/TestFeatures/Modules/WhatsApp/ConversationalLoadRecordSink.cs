using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

/// <summary>
/// AB-338: a neutral owner of the captures loaded conversing. It keeps what each receipt answered and answers the same to a retry, as
/// the owner's receipt does; it can fail once (a restart between the steps) and say that the version is no longer conversed, with the
/// version that is (CC-D10). It never imports BusinessForms: the real capture is proved by the composition test.
/// </summary>
internal sealed class ConversationalLoadRecordSink : IStructuredRecordSink
{
    private readonly Dictionary<Guid, StructuredRecordCaptureResponse> answered = [];
    private long number = 40;
    public List<StructuredRecordCaptureRequest> Captures { get; } = [];
    public Queue<StructuredRecordCaptureResponse> Next { get; } = new();
    public bool FailOnce { get; set; }
    public StructuredConversationVersionMove? Move { get; set; }
    public int MoveRequests { get; private set; }

    public Task<StructuredRecordCaptureResponse> CaptureConversationAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken)
    {
        Captures.Add(request);
        if (FailOnce)
        {
            FailOnce = false;
            throw new InvalidOperationException("Fictitious restart while the owner captured.");
        }
        if (!answered.TryGetValue(request.SourceReceiptId, out var response))
        {
            response = Next.TryDequeue(out var scripted) ? scripted : new("Completed", Guid.NewGuid(), Interlocked.Increment(ref number), null);
            answered[request.SourceReceiptId] = response;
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
