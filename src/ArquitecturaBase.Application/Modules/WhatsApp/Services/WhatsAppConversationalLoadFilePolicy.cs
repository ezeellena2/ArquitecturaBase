using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, rule 2: the files of a load are the copies of the chat, and they last what the retention of their message lasts, even before
/// the daily purge runs (<see cref="Channels.WhatsAppReceivedDocumentRetentionSource"/>). A load never extends it. Before a summary
/// and when confirming, each copy is checked; one that is gone leaves the load. It only reads: the copies are opened outside any unit
/// of work, as the Flow's file is.
/// </summary>
internal sealed class WhatsAppConversationalLoadFilePolicy(IWhatsAppReceivedDocumentReader documents, IWhatsAppSettingsReader settings,
    IPrivateFileStore store, TimeProvider clock)
{
    /// <summary>The files of the load whose copy is no longer kept, with how to name them.</summary>
    public async Task<IReadOnlyList<WhatsAppConversationalLoadGoneFile>> ListGoneAsync(Guid contactId, IReadOnlyList<WhatsAppConversationalLoadFile> files,
        CancellationToken cancellationToken)
    {
        if (files.Count == 0) return [];
        var retained = await ListRetainedAsync(files, cancellationToken);
        var gone = new List<WhatsAppConversationalLoadGoneFile>();
        foreach (var file in files)
        {
            var row = await documents.FindAsync(contactId, file.MessageId, cancellationToken);
            if (row is not null && retained.Contains(file.MessageId) && row.StorageKey is not null && row.CopySha256 is not null) continue;
            gone.Add(Describe(file, row));
        }
        return gone;
    }

    /// <summary>How the notice names these files, whatever removed their copy.</summary>
    public async Task<IReadOnlyList<WhatsAppConversationalLoadGoneFile>> DescribeAsync(Guid contactId, IReadOnlyList<WhatsAppConversationalLoadFile> files,
        CancellationToken cancellationToken)
    {
        var described = new List<WhatsAppConversationalLoadGoneFile>();
        foreach (var file in files) described.Add(Describe(file, await documents.FindAsync(contactId, file.MessageId, cancellationToken)));
        return described;
    }

    /// <summary>
    /// Step 2 of confirming, outside any unit of work: the bytes of each copy for the capture, with the copy's key as its source, as the
    /// Flow's file goes; the files whose copy went in the meantime are returned apart and never reach the owner.
    /// </summary>
    public async Task<(IReadOnlyList<StructuredRecordFileInput> Inputs, IReadOnlyList<WhatsAppConversationalLoadFile> Missing)> OpenAsync(Guid contactId,
        IReadOnlyList<WhatsAppConversationalLoadFile> files, CancellationToken cancellationToken)
    {
        if (files.Count == 0) return ([], []);
        var retained = await ListRetainedAsync(files, cancellationToken);
        var inputs = new List<StructuredRecordFileInput>();
        var missing = new List<WhatsAppConversationalLoadFile>();
        foreach (var file in files)
        {
            var row = await documents.FindAsync(contactId, file.MessageId, cancellationToken);
            var content = row is { StorageKey: { } key, CopySha256: not null } && retained.Contains(file.MessageId) && store.IsAvailable
                ? await ReadAsync(key, cancellationToken) : null;
            if (row is null || content is null)
            {
                missing.Add(file);
                continue;
            }
            inputs.Add(new StructuredRecordFileInput(file.FieldId, file.Position, row.StorageKey!, file.Type, Name(row), ContentType(row.StorageKey!),
                row.CopySha256!, content));
        }
        return (inputs, missing);
    }

    private async Task<HashSet<Guid>> ListRetainedAsync(IReadOnlyList<WhatsAppConversationalLoadFile> files, CancellationToken cancellationToken)
    {
        var days = (await settings.FindAsync(cancellationToken)).MessageRetentionDays;
        return [.. await documents.ListRetainedMessageIdsAsync([.. files.Select(file => file.MessageId).Distinct()],
            clock.GetUtcNow().UtcDateTime.AddDays(-days), cancellationToken)];
    }

    // A copy is at most what the chat keeps (10 MiB): anything else is not that copy.
    private async Task<byte[]?> ReadAsync(string key, CancellationToken cancellationToken)
    {
        await using var stream = await store.OpenReadAsync(key, cancellationToken);
        if (stream is null) return null;
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken)) > 0)
        {
            if (buffer.Length + read > WhatsAppMessage.MaxDocumentBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return buffer.ToArray();
    }

    private static WhatsAppConversationalLoadGoneFile Describe(WhatsAppConversationalLoadFile file, WhatsAppReceivedDocumentSourceRow? row) =>
        new(file.MessageId, row is null || IsPhoto(row) || row.FileName is null, row?.FileName ?? "", row?.OccurredAtUtc ?? DateTime.UnixEpoch);

    private static bool IsPhoto(WhatsAppReceivedDocumentSourceRow row) =>
        row.ContentType is { } type ? type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            : row.StorageKey is { } key && (key.EndsWith(".jpg", StringComparison.Ordinal) || key.EndsWith(".png", StringComparison.Ordinal));

    // A photo has no name of its own: its copy's.
    private static string Name(WhatsAppReceivedDocumentSourceRow row) => row.FileName ?? Path.GetFileName(row.StorageKey!);

    // The copy's type, by the extension its preparation gave it from the bytes.
    private static string ContentType(string key) => Path.GetExtension(key) switch
    {
        ".jpg" => "image/jpeg",
        ".png" => "image/png",
        ".pdf" => "application/pdf",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        _ => "application/octet-stream",
    };
}
