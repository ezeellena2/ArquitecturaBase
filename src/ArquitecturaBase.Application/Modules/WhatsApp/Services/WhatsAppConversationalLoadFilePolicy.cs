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
    /// Step 1 of confirming: each file as its capture sends it (the copy's key, name, type and SHA-256), sealed with the receipt; null
    /// when a copy is no longer kept, which <see cref="ListGoneAsync"/> says first.
    /// </summary>
    public async Task<IReadOnlyList<WhatsAppConversationalLoadSealedFile>?> SealAsync(Guid contactId, IReadOnlyList<WhatsAppConversationalLoadFile> files,
        CancellationToken cancellationToken)
    {
        var sealedFiles = new List<WhatsAppConversationalLoadSealedFile>();
        foreach (var file in files)
        {
            if (await documents.FindAsync(contactId, file.MessageId, cancellationToken) is not { StorageKey: { } key, CopySha256: { } sha256 } row) return null;
            sealedFiles.Add(new(file.FieldId, file.Position, file.MessageId, file.Type, key, Name(row), ContentType(key), sha256));
        }
        return sealedFiles;
    }

    /// <summary>
    /// Step 2 of confirming, outside any unit of work: the sealed files with the bytes of each copy still kept. A copy that went is sent
    /// without its bytes and never stops the capture: the owner answers a receipt it already saved without reading any file, and rejects
    /// that file otherwise.
    /// </summary>
    public async Task<IReadOnlyList<StructuredRecordFileInput>> OpenAsync(IReadOnlyList<WhatsAppConversationalLoadSealedFile> files,
        CancellationToken cancellationToken)
    {
        if (files.Count == 0) return [];
        var retained = await ListRetainedAsync([.. files.Select(file => file.File)], cancellationToken);
        var inputs = new List<StructuredRecordFileInput>();
        foreach (var file in files)
        {
            var content = retained.Contains(file.MessageId) && store.IsAvailable ? await ReadAsync(file.SourceId, cancellationToken) : null;
            inputs.Add(new StructuredRecordFileInput(file.FieldId, file.Position, file.SourceId, file.Type, file.Name, file.ContentType, file.Sha256, content));
        }
        return inputs;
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

    /// <summary>The type of a question of photos and of one of documents, as the capture compares them.</summary>
    public const string PhotoType = "photo";
    public const string DocumentType = "document";

    // A list asks among ten at most.
    private const int MaxChoices = 10;

    /// <summary>
    /// E5 (rules 2 and 3): where a file of the chat goes in the load. A photo goes to the questions of photos, or to those of documents
    /// when the version has none; a PDF or a Word only to those of documents. More than one asks which, in the order of the version;
    /// <paramref name="fieldId"/> is the one the person chose. One with room takes it while the load holds less than its ten files; a
    /// full one that takes a single file asks to replace it, and one that takes more asks which to take out. Never the same file twice.
    /// </summary>
    public static WhatsAppConversationalLoadPlacement Place(bool photo, Guid messageId, IReadOnlyList<WhatsAppConversationalLoadFileQuestion> questions,
        IReadOnlyList<WhatsAppConversationalLoadFile> files, Guid? fieldId = null)
    {
        if (files.Any(file => file.MessageId == messageId)) return new(WhatsAppConversationalLoadPlacementKind.Already, []);
        var takes = questions.Where(question => question.Type == DocumentType || photo && question.Type == PhotoType).ToArray();
        var candidates = fieldId is { } chosen ? takes.Where(question => question.FieldId == chosen).ToArray()
            : photo && takes.Any(question => question.Type == PhotoType) ? takes.Where(question => question.Type == PhotoType).ToArray()
            : takes;
        if (candidates.Length == 0) return new(WhatsAppConversationalLoadPlacementKind.NoQuestion, []);
        if (candidates.Length > 1)
            return new(WhatsAppConversationalLoadPlacementKind.Ask, [.. candidates.Take(MaxChoices).Select(question => question.FieldId)]);
        var question = candidates[0];
        var held = files.Where(file => file.FieldId == question.FieldId).OrderBy(file => file.Position).ToArray();
        if (held.Length >= question.MaxFiles && question.MaxFiles == 1)
            return new(WhatsAppConversationalLoadPlacementKind.Replace, [question.FieldId], held[0].MessageId);
        if (files.Count >= WhatsAppConversationalLoad.MaxFiles) return new(WhatsAppConversationalLoadPlacementKind.LoadFull, []);
        return held.Length >= question.MaxFiles
            ? new(WhatsAppConversationalLoadPlacementKind.Room, [question.FieldId])
            : new(WhatsAppConversationalLoadPlacementKind.Attach, [question.FieldId]);
    }

    /// <summary>The files with this one last in its question.</summary>
    public static IReadOnlyList<WhatsAppConversationalLoadFile> Attach(IReadOnlyList<WhatsAppConversationalLoadFile> files, Guid fieldId, string type,
        Guid messageId) => [.. files, new(fieldId, files.Count(file => file.FieldId == fieldId), messageId, type)];

    /// <summary>The files without this one, each question numbered again in its order.</summary>
    public static IReadOnlyList<WhatsAppConversationalLoadFile> Remove(IReadOnlyList<WhatsAppConversationalLoadFile> files, Guid messageId)
    {
        var kept = files.Where(file => file.MessageId != messageId).ToArray();
        var positions = kept.GroupBy(file => file.FieldId)
            .SelectMany(question => question.OrderBy(file => file.Position).Select((file, position) => (file.MessageId, position)))
            .ToDictionary(file => file.MessageId, file => file.position);
        return [.. kept.Select(file => file with { Position = positions[file.MessageId] })];
    }

    /// <summary>The files with another in the place of one.</summary>
    public static IReadOnlyList<WhatsAppConversationalLoadFile> Replace(IReadOnlyList<WhatsAppConversationalLoadFile> files, Guid replaced, Guid messageId) =>
        [.. files.Select(file => file.MessageId == replaced ? file with { MessageId = messageId } : file)];

    internal static WhatsAppConversationalLoadGoneFile Describe(WhatsAppConversationalLoadFile file, WhatsAppReceivedDocumentSourceRow? row) =>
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
