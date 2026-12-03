using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using Azure;
using Azure.Core;
using System.Runtime.CompilerServices;
using ArquitecturaBase.Application.Models.Files;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Files;

internal sealed class AzureBlobFileStore : IPrivateFileStore
{
    private readonly BlobContainerClient? container;
    public bool IsAvailable => container is not null;

    public AzureBlobFileStore(IOptions<FileStorageOptions> options)
    {
        var settings = options.Value;
        if (!settings.Enabled) return;
        container = CreateServiceClient(settings).GetBlobContainerClient(settings.ContentContainer);
    }

    internal static BlobServiceClient CreateServiceClient(FileStorageOptions settings)
    {
        var clientOptions = new BlobClientOptions();
        // Idempotent reads/writes with deterministic keys: SDK retries suffice. Never log names, bytes or keys.
        clientOptions.Retry.MaxRetries = 2;
        clientOptions.Retry.Delay = TimeSpan.FromMilliseconds(250);
        clientOptions.Retry.MaxDelay = TimeSpan.FromSeconds(2);
        clientOptions.Retry.NetworkTimeout = TimeSpan.FromSeconds(30);
        clientOptions.Diagnostics.IsLoggingEnabled = false;
        clientOptions.Diagnostics.IsDistributedTracingEnabled = false;
        return settings.CredentialMode == "ConnectionString"
            ? new BlobServiceClient(settings.ConnectionString, clientOptions)
            : new BlobServiceClient(new Uri(settings.ServiceUri), Credential(settings), clientOptions);
    }

    public async Task WriteAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        await GetContainer().GetBlobClient(key).UploadAsync(content,
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, cancellationToken);
    }

    public async Task<bool> WriteOnceAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        try
        {
            await GetContainer().GetBlobClient(key).UploadAsync(content,
                new BlobUploadOptions
                {
                    HttpHeaders = new BlobHttpHeaders { ContentType = contentType },
                    Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
                }, cancellationToken);
            return true;
        }
        catch (RequestFailedException exception) when (
            exception.Status == 409 && exception.ErrorCode == "BlobAlreadyExists"
            || exception.Status == 412 && exception.ErrorCode == "ConditionNotMet")
        {
            return false;
        }
    }

    public async Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var response = await GetContainer().GetBlobClient(key).DownloadStreamingAsync(cancellationToken: cancellationToken);
            return response.Value.Content;
        }
        catch (Azure.RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    public async Task<PrivateFileHeader?> ReadHeaderAsync(string key, int headerBytes, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(headerBytes);
        try
        {
            var blob = GetContainer().GetBlobClient(key);
            var properties = (await blob.GetPropertiesAsync(cancellationToken: cancellationToken)).Value;
            if (properties.ContentLength == 0) return new PrivateFileHeader(0, []);

            var length = (int)Math.Min(properties.ContentLength, headerBytes);
            var range = await blob.DownloadContentAsync(
                new BlobDownloadOptions { Range = new HttpRange(0, length) },
                cancellationToken);
            return new PrivateFileHeader(properties.ContentLength, range.Value.Content.ToArray());
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        await GetContainer().GetBlobClient(key).DeleteIfExistsAsync(cancellationToken: cancellationToken);

    public async Task DeleteIfUnchangedAsync(string key, string version, CancellationToken cancellationToken)
    {
        try
        {
            await GetContainer().GetBlobClient(key).DeleteIfExistsAsync(
                conditions: new BlobRequestConditions { IfMatch = new ETag(version) }, cancellationToken: cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.Status == 412 && exception.ErrorCode == "ConditionNotMet")
        {
            // Uploaded again after the listing: the newer object stays.
        }
    }

    public async IAsyncEnumerable<PrivateFileObjectRow> ListAsync(DateTime olderThanUtc, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var blob in GetContainer().GetBlobsAsync(cancellationToken: cancellationToken))
            if (blob.Properties.LastModified is { } modified && modified.UtcDateTime < olderThanUtc && blob.Properties.ETag is { } etag)
                yield return new(blob.Name, modified.UtcDateTime, etag.ToString());
    }

    private BlobContainerClient GetContainer() => container ?? throw new InvalidOperationException("Private file storage is not configured.");

    private static TokenCredential Credential(FileStorageOptions settings) => settings.CredentialMode switch
    {
        "AzureCli" => new AzureCliCredential(new AzureCliCredentialOptions { TenantId = settings.TenantId }),
        "VisualStudio" => new VisualStudioCredential(new VisualStudioCredentialOptions { TenantId = settings.TenantId }),
        "ManagedIdentity" => new ManagedIdentityCredential(string.IsNullOrEmpty(settings.ManagedIdentityClientId)
            ? ManagedIdentityId.SystemAssigned : ManagedIdentityId.FromUserAssignedClientId(settings.ManagedIdentityClientId)),
        _ => throw new InvalidOperationException("An explicit file storage credential mode is required."),
    };
}
