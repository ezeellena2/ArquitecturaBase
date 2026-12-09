using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using System.Globalization;
using System.Text;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Models.Files;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class BusinessFormFileRecorder(IPrivateFileStore store, IFileContentProcessor processor, IFormSettingsReader settings, IFormRecordRepository records, IStoredFileRepository storedFiles)
{
    public async Task<Result<IReadOnlyList<PreparedFormFile>>> PrepareAsync(StructuredRecordCaptureRequest request, CancellationToken cancellationToken)
    {
        var files = request.Files ?? [];
        if (files.Count == 0) return Array.Empty<PreparedFormFile>();
        if (!store.IsAvailable) return FileErrors.StorageUnavailable;
        if (files.Count > 10 || files.Sum(Length) > 100L * 1024 * 1024) return FileErrors.TooLarge;
        if (files.GroupBy(file => file.FieldId).Any(group => !group.Select(file => file.Position).Order().SequenceEqual(Enumerable.Range(0, group.Count()))))
            return FileErrors.InvalidMetadata;
        var metadata = new List<(StructuredRecordFileInput Input, string Name)>();
        // RC4-A: «Tamaño máximo por archivo» of Configuración › Formularios, as it is when the response arrives.
        var maxBytes = (await settings.FindAsync(cancellationToken)).MaxFileSizeMiB * 1024L * 1024;
        foreach (var input in files)
        {
            if (input.FieldId == Guid.Empty || input.Type is not ("photo" or "document") || input.Content is null && input.OpenReadStream is null
                || string.IsNullOrWhiteSpace(input.Name) || input.Name.Length > 255 || input.Name.Any(char.IsControl)
                || input.Name.Contains('/') || input.Name.Contains('\\') || !StorableText.IsStorable(input.Name.AsSpan())) return FileErrors.AtField(FileErrors.InvalidMetadata, input.FieldId);
            if (Length(input) <= 0 || Length(input) > maxBytes) return FileErrors.AtField(FileErrors.TooLarge, input.FieldId);
            var name = DownloadName(input.Name, input.ContentType);
            if (name.Length == 0) return FileErrors.AtField(FileErrors.InvalidType, input.FieldId);
            if (name.Length > 255) return FileErrors.AtField(FileErrors.InvalidMetadata, input.FieldId);
            metadata.Add((input, name));
        }
        var verified = new List<(StructuredRecordFileInput Input, ProcessedPrivateFile Content, string Name)>();
        foreach (var (input, name) in metadata)
        {
            var result = await VerifyAsync(input, maxBytes, cancellationToken);
            if (result.IsFailure) return FileErrors.AtField(result.Error, input.FieldId);
            verified.Add((input, result.Value, name));
        }
        var prepared = new List<PreparedFormFile>();
        foreach (var (input, content, name) in verified)
        {
            // A changed replay has a different hash/key and cannot overwrite an already confirmed original.
            var key = "responses/" + request.SourceReceiptId.ToString("N") + "/" + input.FieldId.ToString("N") + "/"
                + input.Position.ToString(CultureInfo.InvariantCulture) + "-" + content.Sha256;
            await using var original = Open(input);
            await store.WriteAsync(key, original, input.ContentType, cancellationToken);
            string? thumbnailKey = null;
            if (content.Thumbnail is { } bytes)
            {
                thumbnailKey = key + ".thumb.jpg";
                await using var thumbnail = new MemoryStream(bytes, false);
                await store.WriteAsync(thumbnailKey, thumbnail, "image/jpeg", cancellationToken);
            }
            prepared.Add(new(input.FieldId, input.Position, input.Type, StoredFile.Create(request.ActorUserId, name,
                input.ContentType, Length(input), content.Sha256, key, thumbnailKey)));
        }
        return prepared;
    }

    private async Task<Result<ProcessedPrivateFile>> VerifyAsync(StructuredRecordFileInput input, long maximumBytes, CancellationToken cancellationToken)
    {
        if (input.OpenReadStream is null)
            return processor.Process(input.Content!, input.ContentType, input.Sha256, maximumBytes, input.Type == "photo");
        await using var stream = Open(input);
        if (stream.Length != input.Length) return FileErrors.InvalidMetadata;
        return await processor.ProcessAsync(stream, input.ContentType, input.Sha256, maximumBytes, input.Type == "photo", cancellationToken);
    }

    private static long Length(StructuredRecordFileInput input) => input.Content?.LongLength ?? input.Length;

    private static Stream Open(StructuredRecordFileInput input) =>
        input.OpenReadStream?.Invoke() ?? new MemoryStream(input.Content!, false);
    /// <summary>
    /// Attaches the uploaded files to the record. A correction also keeps files of the response it replaces: they point to the
    /// same stored file and go first in their question, in their order, followed by the new ones.
    /// </summary>
    public IReadOnlyList<FormRecordFileRow> Record(BusinessFormRecord record, IReadOnlyList<PreparedFormFile> files,
        IReadOnlyList<FormRecordFileRow>? kept = null)
    {
        var rows = new List<FormRecordFileRow>();
        var keptCount = new Dictionary<Guid, int>();
        foreach (var file in (kept ?? []).OrderBy(file => file.Position))
        {
            var position = keptCount.GetValueOrDefault(file.FieldId);
            keptCount[file.FieldId] = position + 1;
            records.Add(BusinessFormRecordFile.Create(record.DefinitionId, record.Id, file.FieldId, file.FileId, position));
            rows.Add(file with { RecordId = record.Id, Position = position });
        }
        foreach (var file in files)
        {
            var position = keptCount.GetValueOrDefault(file.FieldId) + file.Position;
            storedFiles.Add(file.File);
            records.Add(BusinessFormRecordFile.Create(record.DefinitionId, record.Id, file.FieldId, file.File.Id, position));
            rows.Add(new(record.Id, file.FieldId, file.File.Id, position, file.File.Name, file.File.ContentType, file.File.Size,
                file.File.ThumbnailKey is not null));
        }
        return rows;
    }
    private static string DownloadName(string original, string contentType)
    {
        var extension = contentType switch
        {
            "image/jpeg" => ".jpg", "image/png" => ".png", "application/pdf" => ".pdf",
            "application/msword" => ".doc", "application/vnd.ms-excel" => ".xls",
            "application/vnd.openxmlformats-officedocument.wordprocessingml.document" => ".docx",
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet" => ".xlsx", _ => ""
        };
        if (extension.Length == 0) return "";
        var clean = new StringBuilder();
        foreach (var rune in original.Normalize(NormalizationForm.FormC).EnumerateRunes())
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.Format && !"<>:\"/\\|?*".Contains(rune.ToString(), StringComparison.Ordinal))
                clean.Append(rune);
        var stem = Path.GetFileNameWithoutExtension(clean.ToString()).Trim(' ', '.');
        return (stem.Length == 0 ? "file" : stem) + extension;
    }

}

internal sealed record PreparedFormFile(Guid FieldId, int Position, string Type, StoredFile File)
{
    public override string ToString() => "PreparedFormFile { Content = [REDACTED] }";
}
