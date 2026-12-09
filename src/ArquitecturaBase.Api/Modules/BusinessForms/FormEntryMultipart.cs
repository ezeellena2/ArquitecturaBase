using System.Security.Cryptography;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Net.Http.Headers;

namespace ArquitecturaBase.Api.Modules.BusinessForms;

internal static class FormEntryMultipart
{
    // Retain the digest during the transport's only buffering pass. Replay verification can then compare the
    // original request fingerprint without opening an IFormFile or checking the binary file formats again.
    internal static async Task<IFormCollection> ReadAsync(HttpContext http, MediaTypeHeaderValue mediaType,
        FormOptions options, CancellationToken cancellationToken)
    {
        var boundary = HeaderUtilities.RemoveQuotes(mediaType.Boundary);
        if (string.IsNullOrWhiteSpace(boundary.Value) || boundary.Length > options.MultipartBoundaryLengthLimit)
            throw new InvalidDataException("Invalid multipart boundary.");
        var reader = new MultipartReader(boundary.Value!, http.Request.Body)
        {
            HeadersCountLimit = options.MultipartHeadersCountLimit,
            HeadersLengthLimit = options.MultipartHeadersLengthLimit,
            BodyLengthLimit = FormEntryUploadSlotAttribute.MaximumRequestBytes,
        };
        var values = new KeyValueAccumulator();
        var files = new FormFileCollection();
        for (var count = 0; await reader.ReadNextSectionAsync(cancellationToken) is { } section; count++)
        {
            if (count >= options.ValueCountLimit
                || !ContentDispositionHeaderValue.TryParse(section.ContentDisposition, out var disposition))
                throw new InvalidDataException("Invalid multipart section.");
            if (disposition.IsFileDisposition())
                files.Add(await BufferAsync(http.Response, new FileMultipartSection(section, disposition), options, cancellationToken));
            else if (disposition.IsFormDisposition())
            {
                // The transport may receive UTF-8, UTF-16 or UTF-32. Bound the bytes before the reader builds a string.
                await using var buffer = Buffer(section.Body, options, (long)options.ValueLengthLimit * 4 + 4);
                section.Body = buffer;
                var field = new FormMultipartSection(section, disposition);
                var value = await field.GetValueAsync(cancellationToken);
                if (field.Name.Length > options.KeyLengthLimit || value.Length > options.ValueLengthLimit)
                    throw new InvalidDataException("Multipart form value exceeds its limit.");
                values.Append(field.Name, value);
            }
        }
        return new FormCollection(values.GetResults(), files);
    }

    private static async Task<FormFile> BufferAsync(HttpResponse response, FileMultipartSection file, FormOptions options, CancellationToken cancellationToken)
    {
        var buffer = Buffer(file.Section.Body, options, FormEntryUploadSlotAttribute.MaximumRequestBytes);
        response.RegisterForDispose(buffer);
        var hash = await SHA256.HashDataAsync(buffer, cancellationToken);
        buffer.Position = 0;
        return new FormEntryBufferedFile(buffer, file.Name, file.FileName, Convert.ToHexStringLower(hash))
        {
            Headers = new HeaderDictionary(file.Section.Headers ?? new Dictionary<string, Microsoft.Extensions.Primitives.StringValues>()),
        };
    }

    private static FileBufferingReadStream Buffer(Stream stream, FormOptions options, long limit) =>
        new(stream, options.MemoryBufferThreshold, limit, TempDirectory);

    private static string TempDirectory() =>
        Environment.GetEnvironmentVariable("ASPNETCORE_TEMP") is { Length: > 0 } directory ? directory : Path.GetTempPath();
}

internal sealed class FormEntryBufferedFile(Stream buffer, string name, string fileName, string sha256)
    : FormFile(buffer, 0, buffer.Length, name, fileName)
{
    internal string Sha256 { get; } = sha256;
}
