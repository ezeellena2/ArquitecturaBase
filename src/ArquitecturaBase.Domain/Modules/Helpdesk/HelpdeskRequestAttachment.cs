using ArquitecturaBase.Domain.Common;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

/// <summary>Una captura del pedido: el archivo privado guardado y su orden, que da el nombre estable del adjunto en Jira.</summary>
public sealed class HelpdeskRequestAttachment : Entity
{
    private HelpdeskRequestAttachment() { }

    public Guid RequestId { get; private set; }
    public Guid StoredFileId { get; private set; }
    public int Position { get; private set; }

    internal static HelpdeskRequestAttachment Create(Guid requestId, Guid storedFileId, int position)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(storedFileId, Guid.Empty);
        return new() { RequestId = requestId, StoredFileId = storedFileId, Position = position };
    }
}
