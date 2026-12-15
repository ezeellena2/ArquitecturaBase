using System.Globalization;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Channels;

/// <summary>AB-338: what a channel shows of the loads it conversed and of the responses they saved.</summary>
internal sealed class BusinessFormConversationSource(FormConversationViewPolicy views, IFormRecordReader records, IFormEntryReader entries,
    IPermissionService? permissions = null)
    : IStructuredConversationSource
{
    public Task<bool> CanCreateAsync(Guid recipientUserId, CancellationToken cancellationToken) =>
        recipientUserId != Guid.Empty && permissions is not null
            ? permissions.HasPermissionAsync(recipientUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken)
            : Task.FromResult(false);

    public Task<StructuredConversationView?> ViewAsync(StructuredConversationViewRequest request, CancellationToken cancellationToken) =>
        views.ViewAsync(request, cancellationToken);

    public async Task<IReadOnlyList<StructuredConversationSaved>> ListSavedAsync(IReadOnlyCollection<Guid> sourceReceiptIds, string culture,
        CancellationToken cancellationToken)
    {
        if (sourceReceiptIds.Count == 0) return [];
        var batch = await records.FindBatchAsync(sourceReceiptIds.Distinct().ToArray(), null, cancellationToken);
        var states = await entries.ListStatesAsync([.. batch.Rows.Select(row => row.RecordId)], cancellationToken);
        var saved = new List<StructuredConversationSaved>();
        foreach (var row in batch.Rows)
        {
            if (!states.TryGetValue(row.RecordId, out var state)) continue;
            var name = FormDraftPolicy.Read<Dictionary<string, string>>(row.NameJson);
            saved.Add(new(row.SourceReceiptId, row.RecordId, row.Prefix + "-" + row.Number.ToString("D6", CultureInfo.InvariantCulture),
                row.DefinitionId, row.VersionId, row.VersionNumber,
                FormRecordPresentationPolicy.Text(name, batch.Versions[row.VersionId].DisplayCulture(culture)), state)
            {
                AppPath = FormAuthoringSummaryPolicy.RecordPath(row.DefinitionId, row.RecordId),
            });
        }
        return saved;
    }
}
