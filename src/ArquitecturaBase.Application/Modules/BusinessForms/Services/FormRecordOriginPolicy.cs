using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;
internal sealed class FormRecordOriginPolicy(IEnumerable<IStructuredRecordOriginSource> sources)
{
    public static StructuredRecordOrigin FromApp(Guid sourceReceiptId, Guid actorUserId, string? actorName, DateTime submittedAtUtc) =>
        new(sourceReceiptId, FormEntryChannel.Id, actorUserId, actorName, submittedAtUtc, null, null, nameof(StructuredRecordSenderKind.Manual));

    public async Task<Dictionary<Guid, StructuredRecordOrigin>> ListAsync(Guid actor, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var result = new Dictionary<Guid, StructuredRecordOrigin>();
        foreach (var source in sources)
            foreach (var origin in await source.ListAsync(actor, ids, cancellationToken))
                result.Add(origin.SourceReceiptId, origin);
        return result;
    }
}
