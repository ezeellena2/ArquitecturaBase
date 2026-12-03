using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Files;

internal sealed class AzureBlobUploadGrantIssuer : IPrivateFileUploadGrantIssuer, IDisposable
{
    private readonly BlobServiceClient? service;
    private readonly BlobContainerClient? container;
    private readonly bool isConnectionString;
    private readonly TimeProvider timeProvider;
    private readonly Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<UserDelegationKey>>? delegationKeyFactory;
    private readonly Func<CancellationToken, Task>? localCorsConfigurator;
    private readonly SemaphoreSlim localCorsGate = new(1, 1);
    private bool localCorsConfigured;

    public AzureBlobUploadGrantIssuer(IOptions<FileStorageOptions> options, TimeProvider timeProvider)
        : this(options, timeProvider, null, null)
    {
    }

    internal AzureBlobUploadGrantIssuer(
        IOptions<FileStorageOptions> options,
        TimeProvider timeProvider,
        Func<DateTimeOffset, DateTimeOffset, CancellationToken, Task<UserDelegationKey>>? delegationKeyFactory,
        Func<CancellationToken, Task>? localCorsConfigurator = null)
    {
        this.timeProvider = timeProvider;
        this.delegationKeyFactory = delegationKeyFactory;
        this.localCorsConfigurator = localCorsConfigurator;
        var settings = options.Value;
        if (!settings.Enabled) return;

        isConnectionString = settings.CredentialMode == "ConnectionString";
        service = AzureBlobFileStore.CreateServiceClient(settings);
        container = service.GetBlobContainerClient(settings.ContentContainer);
        UploadOrigin = container.Uri.GetLeftPart(UriPartial.Authority);
    }

    public bool IsAvailable => container is not null;

    public string? UploadOrigin { get; }

    public async Task<Uri> CreateUploadGrantAsync(string key, DateTime expiresAtUtc, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        var targetContainer = container ?? throw new InvalidOperationException("Private file storage is not configured.");

        var now = timeProvider.GetUtcNow();
        var expiresOn = new DateTimeOffset(DateTime.SpecifyKind(expiresAtUtc, DateTimeKind.Utc));
        if (expiresOn <= now || expiresOn - now > IPrivateFileUploadGrantIssuer.MaxLifetime)
        {
            throw new ArgumentOutOfRangeException(nameof(expiresAtUtc), "An upload grant must expire in the future and within one hour.");
        }

        var blob = targetContainer.GetBlobClient(key);
        var isLocalEmulator = isConnectionString && blob.Uri.Scheme == Uri.UriSchemeHttp;
        if (isLocalEmulator)
        {
            await EnsureLocalEmulatorCorsAsync(cancellationToken);
        }

        var sas = new BlobSasBuilder
        {
            BlobContainerName = targetContainer.Name,
            BlobName = key,
            Resource = "b",
            ExpiresOn = expiresOn,
            Protocol = isLocalEmulator ? SasProtocol.HttpsAndHttp : SasProtocol.Https,
        };
        sas.SetPermissions(isLocalEmulator ? BlobSasPermissions.Create | BlobSasPermissions.Write : BlobSasPermissions.Create);

        if (isConnectionString) return blob.GenerateSasUri(sas);

        var delegationKey = delegationKeyFactory is not null
            ? await delegationKeyFactory(now, expiresOn, cancellationToken)
            : (await service!.GetUserDelegationKeyAsync(now, expiresOn, cancellationToken)).Value;
        var builder = new BlobUriBuilder(blob.Uri)
        {
            Sas = sas.ToSasQueryParameters(delegationKey, new BlobUriBuilder(blob.Uri).AccountName),
        };
        return builder.ToUri();
    }

    public void Dispose() => localCorsGate.Dispose();

    private async Task EnsureLocalEmulatorCorsAsync(CancellationToken cancellationToken)
    {
        if (localCorsConfigured) return;
        await localCorsGate.WaitAsync(cancellationToken);
        try
        {
            if (localCorsConfigured) return;
            if (localCorsConfigurator is not null)
            {
                await localCorsConfigurator(cancellationToken);
            }
            else
            {
                var properties = (await service!.GetPropertiesAsync(cancellationToken)).Value;
                if (!properties.Cors.Any(rule =>
                    rule.AllowedOrigins == "*"
                    && rule.AllowedMethods.Contains("PUT", StringComparison.OrdinalIgnoreCase)
                    && rule.AllowedMethods.Contains("OPTIONS", StringComparison.OrdinalIgnoreCase)))
                {
                    properties.Cors.Add(new BlobCorsRule
                    {
                        AllowedOrigins = "*",
                        AllowedMethods = "PUT,OPTIONS",
                        AllowedHeaders = "*",
                        ExposedHeaders = "ETag,x-ms-request-id",
                        MaxAgeInSeconds = 3600,
                    });
                    await service.SetPropertiesAsync(properties, cancellationToken);
                }
            }

            localCorsConfigured = true;
        }
        finally
        {
            localCorsGate.Release();
        }
    }
}
