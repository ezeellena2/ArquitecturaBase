using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Channels;

/// <summary>Adapts the optional BusinessForms service to the core's structured-record channel.</summary>
internal sealed class BusinessFormRecordCaptureSink(IBusinessFormRecordCaptureService capture, FormConversationCapturePolicy conversation,
    FormConversationMovePolicy moves)
    : IStructuredRecordSink
{
    public Task<StructuredRecordCaptureResponse> CaptureAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken) =>
        capture.CaptureAsync(request, cancellationToken);

    public Task<StructuredRecordCaptureResponse?> FindExistingReceiptAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken) =>
        capture.FindExistingReceiptAsync(request, cancellationToken);

    public Task<StructuredRecordCaptureResponse> CaptureConversationAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken) =>
        conversation.CaptureAsync(request, cancellationToken);

    public Task<StructuredConversationVersionMove?> FindConversationMoveAsync(Guid definitionId, Guid versionId,
        IReadOnlyDictionary<string, string> answers, IReadOnlyCollection<Guid> fileFieldIds, CancellationToken cancellationToken) =>
        moves.FindAsync(definitionId, versionId, answers, fileFieldIds, cancellationToken);
}
