using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>Neutral capture port; source-specific identity and transport metadata stay with the channel.</summary>
public interface IStructuredRecordSink
{
    Task<StructuredRecordCaptureResponse> CaptureAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken);

    Task<StructuredRecordCaptureResponse?> FindExistingReceiptAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Records a response a person loaded conversing through a channel. The owner builds the offer of its catalogs and checks that the
    /// version is still offered to converse, so <see cref="StructuredRecordCaptureRequest.Catalogs"/> is ignored. A retry with the same
    /// receipt, answers and files returns what the receipt kept, even after the catalogs or the version changed. A rejection for a lost
    /// permission keeps no receipt, so it is decided again.
    /// </summary>
    Task<StructuredRecordCaptureResponse> CaptureConversationAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken);
}
