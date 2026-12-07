namespace ArquitecturaBase.Application.Models.Delivery;

public sealed record DeliveryMessageResponse(Guid Id, string MessageType, string ProtectedPayload)
{
    /// <summary>H3: when the message stops being worth sending, so a worker that waits for its turn knows when to give up.</summary>
    public DateTime? ExpiresAtUtc { get; init; }

    /// <summary>MW3: how many send attempts already failed transiently, for channels that cap their retries.</summary>
    public int SendFailures { get; init; }

    public override string ToString() => nameof(DeliveryMessageResponse);
}
