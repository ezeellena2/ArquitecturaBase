using System.Net;
using System.Text;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Files;
using ArquitecturaBase.Infrastructure.Files;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Blobs.Specialized;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Files;

public sealed class AzureBlobUploadGrantIntegrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_grant_uploads_blocks_and_commits_with_cors_without_allowing_read_list_or_overwrite_and_an_expired_grant_fails()
    {
        await using var emulator = new AzuriteFixture();
        await emulator.StartAsync(Ct);

        var options = Options.Create(new FileStorageOptions
        {
            Enabled = true,
            ContentContainer = "files-content",
            CredentialMode = "ConnectionString",
            ConnectionString = emulator.ConnectionString,
        });
        var now = TimeProvider.System.GetUtcNow();
        var clock = new FakeTimeProvider(now);
        var store = new AzureBlobFileStore(options);
        using var issuer = new AzureBlobUploadGrantIssuer(options, clock);

        const string key = "uploads/user-1/recording-1";
        var grantUri = await issuer.CreateUploadGrantAsync(key, now.UtcDateTime.AddHours(1), Ct);

        // Browser preflight (CORS OPTIONS for PUT + If-None-Match) succeeds on local Azurite.
        using (var http = new HttpClient())
        using (var preflight = new HttpRequestMessage(HttpMethod.Options, grantUri))
        {
            preflight.Headers.Add("Origin", "https://localhost:5173");
            preflight.Headers.Add("Access-Control-Request-Method", "PUT");
            preflight.Headers.Add("Access-Control-Request-Headers", "content-type,if-none-match,x-ms-version");
            using var preflightResponse = await http.SendAsync(preflight, Ct);
            Assert.Equal(HttpStatusCode.OK, preflightResponse.StatusCode);
            Assert.True(preflightResponse.Headers.Contains("Access-Control-Allow-Origin"));
        }

        // Upload in two parts (Put Block + Put Block List with If-None-Match: *) using only the grant URL.
        byte[] part1 = [0x00, 0x00, 0x00, 0x18, (byte)'f', (byte)'t', (byte)'y', (byte)'p'];
        byte[] part2 = [(byte)'m', (byte)'p', (byte)'4', (byte)'2', 1, 2, 3, 4];
        string block1 = Convert.ToBase64String(Encoding.ASCII.GetBytes("block-0001"));
        string block2 = Convert.ToBase64String(Encoding.ASCII.GetBytes("block-0002"));
        var createOnlyConditions = new CommitBlockListOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
        };

        var blockBlob = new BlockBlobClient(grantUri);
        await using (var s1 = new MemoryStream(part1)) await blockBlob.StageBlockAsync(block1, s1, cancellationToken: Ct);
        await using (var s2 = new MemoryStream(part2)) await blockBlob.StageBlockAsync(block2, s2, cancellationToken: Ct);
        await blockBlob.CommitBlockListAsync([block1, block2], createOnlyConditions, Ct);

        // ReadHeaderAsync reads total size and leading bytes without loading the whole blob, and returns null when absent.
        var header = await store.ReadHeaderAsync(key, 8, Ct);
        Assert.NotNull(header);
        Assert.Equal(part1.Length + part2.Length, header.Size);
        Assert.Equal(part1, header.Header);
        Assert.Null(await store.ReadHeaderAsync("uploads/user-1/missing", 8, Ct));

        byte[] expected = [.. part1, .. part2];
        await using (var full = await store.OpenReadAsync(key, Ct))
        {
            Assert.NotNull(full);
            using var copy = new MemoryStream();
            await full.CopyToAsync(copy, Ct);
            Assert.Equal(expected, copy.ToArray());
        }

        // Reading is forbidden.
        var readFailure = await Assert.ThrowsAsync<RequestFailedException>(() => blockBlob.DownloadStreamingAsync(cancellationToken: Ct));
        Assert.Equal(403, readFailure.Status);

        // Listing the container with the SAS is forbidden.
        var containerUri = new BlobUriBuilder(grantUri) { BlobName = "" }.ToUri();
        var listFailure = await Assert.ThrowsAsync<RequestFailedException>(async () =>
        {
            await foreach (var _ in new BlobContainerClient(containerUri).GetBlobsAsync(cancellationToken: Ct))
            {
            }
        });
        Assert.Equal(403, listFailure.Status);

        // Overwriting an existing object is forbidden, even with a fresh grant for the same key.
        var secondGrant = await issuer.CreateUploadGrantAsync(key, now.UtcDateTime.AddHours(1), Ct);
        var overwriteBlob = new BlockBlobClient(secondGrant);
        await using (var otherBlock = new MemoryStream([9, 9, 9]))
        {
            await overwriteBlob.StageBlockAsync(block1, otherBlock, cancellationToken: Ct);
            var commitOverwriteFailure = await Assert.ThrowsAsync<RequestFailedException>(() =>
                overwriteBlob.CommitBlockListAsync([block1], createOnlyConditions, Ct));
            Assert.Contains(commitOverwriteFailure.Status, new[] { 409, 412 });
        }

        // Original content is intact.
        await using (var preserved = await store.OpenReadAsync(key, Ct))
        {
            Assert.NotNull(preserved);
            using var copy = new MemoryStream();
            await preserved.CopyToAsync(copy, Ct);
            Assert.Equal(expected, copy.ToArray());
        }

        // Without the condition, Azurite overwrites: it refuses sp=c on block uploads, so its grant is sp=cw. In Azure the grant is sp=c
        // (AzureBlobUploadGrantIssuerTests) and this same commit gets 403: there the permission forbids overwriting, here only the
        // If-None-Match that the front sends.
        Assert.Contains("sp=cw", secondGrant.Query, StringComparison.Ordinal);
        await using (var unconditional = new MemoryStream([7, 7, 7]))
        {
            await overwriteBlob.StageBlockAsync(block2, unconditional, cancellationToken: Ct);
            await overwriteBlob.CommitBlockListAsync([block2], cancellationToken: Ct);
        }

        await using (var overwritten = await store.OpenReadAsync(key, Ct))
        {
            Assert.NotNull(overwritten);
            using var copy = new MemoryStream();
            await overwritten.CopyToAsync(copy, Ct);
            Assert.Equal([7, 7, 7], copy.ToArray());
        }

        // Expired grant fails.
        var pastClock = new FakeTimeProvider(now.AddMinutes(-15));
        using var pastIssuer = new AzureBlobUploadGrantIssuer(options, pastClock);
        var expiredGrant = await pastIssuer.CreateUploadGrantAsync("uploads/user-1/expired", pastClock.GetUtcNow().UtcDateTime.AddMinutes(5), Ct);
        await using var expiredStream = new MemoryStream([1, 2, 3]);
        var expiredFailure = await Assert.ThrowsAsync<RequestFailedException>(() =>
            new BlockBlobClient(expiredGrant).StageBlockAsync(block1, expiredStream, cancellationToken: Ct));
        Assert.Equal(403, expiredFailure.Status);
    }
}
