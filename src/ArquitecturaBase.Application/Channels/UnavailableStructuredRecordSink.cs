using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Channels;

internal sealed class UnavailableStructuredRecordSink : IStructuredRecordSink
{
    public Task<StructuredRecordCaptureResponse> CaptureAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new StructuredRecordCaptureResponse("Unavailable", null, null, null));
    }

    public Task<StructuredRecordCaptureResponse> CaptureConversationAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken) =>
        CaptureAsync(request, cancellationToken);

    public Task<StructuredRecordCaptureResponse?> FindExistingReceiptAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<StructuredRecordCaptureResponse?>(null);
    }
}
