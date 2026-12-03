using System.Security.Cryptography;
using ArquitecturaBase.Infrastructure.Files;
using Azure.Storage.Blobs.Models;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Files;

public sealed class AzureBlobUploadGrantIssuerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Disabled_storage_has_no_upload_grant_issuer()
    {
        using var issuer = new AzureBlobUploadGrantIssuer(Options.Create(new FileStorageOptions()), new FakeTimeProvider());

        Assert.False(issuer.IsAvailable);
        Assert.Null(issuer.UploadOrigin);
    }

    [Theory]
    [InlineData("ManagedIdentity")]
    [InlineData("AzureCli")]
    [InlineData("VisualStudio")]
    public async Task Cloud_modes_sign_a_user_delegation_sas_only_to_create_that_key_over_https_until_expiry(string credentialMode)
    {
        var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var expiresAtUtc = now.UtcDateTime.AddHours(1);
        var clock = new FakeTimeProvider(now);
        (DateTimeOffset StartsOn, DateTimeOffset ExpiresOn)? requested = null;
        var delegationKey = BlobsModelFactory.UserDelegationKey(
            "11111111-1111-1111-1111-111111111111",
            "22222222-2222-2222-2222-222222222222",
            now,
            new DateTimeOffset(expiresAtUtc, TimeSpan.Zero),
            "b",
            "2024-11-04",
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

        using var issuer = new AzureBlobUploadGrantIssuer(
            Options.Create(new FileStorageOptions
            {
                Enabled = true,
                ContentContainer = "files-content",
                CredentialMode = credentialMode,
                ServiceUri = "https://instalacion.blob.core.windows.net",
            }),
            clock,
            (startsOn, expiresOn, _) =>
            {
                requested = (startsOn, expiresOn);
                return Task.FromResult(delegationKey);
            });

        Assert.True(issuer.IsAvailable);
        Assert.Equal("https://instalacion.blob.core.windows.net", issuer.UploadOrigin);
        var uri = await issuer.CreateUploadGrantAsync("uploads/user-1/video-1", expiresAtUtc, Ct);

        Assert.Equal((now, new DateTimeOffset(expiresAtUtc, TimeSpan.Zero)), requested);
        Assert.Equal("https", uri.Scheme);
        Assert.Equal("instalacion.blob.core.windows.net", uri.Host);
        Assert.Equal("/files-content/uploads/user-1/video-1", uri.AbsolutePath);

        var query = ParseQuery(uri);
        Assert.Equal("c", query["sp"]);
        Assert.Equal("b", query["sr"]);
        Assert.Equal("https", query["spr"]);
        Assert.Equal("2026-12-03T13:00:00Z", query["se"]);
        Assert.Equal("11111111-1111-1111-1111-111111111111", query["skoid"]);
        Assert.Equal("22222222-2222-2222-2222-222222222222", query["sktid"]);
        Assert.False(string.IsNullOrWhiteSpace(query["sig"]));
    }

    [Fact]
    public async Task Connection_string_mode_over_https_signs_a_service_sas_only_to_create_that_key_until_expiry()
    {
        var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var expiresAtUtc = now.UtcDateTime.AddMinutes(45);
        var clock = new FakeTimeProvider(now);
        var accountKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var issuer = new AzureBlobUploadGrantIssuer(
            Options.Create(new FileStorageOptions
            {
                Enabled = true,
                ContentContainer = "files-content",
                CredentialMode = "ConnectionString",
                ConnectionString = $"DefaultEndpointsProtocol=https;AccountName=devstoreaccount1;AccountKey={accountKey};BlobEndpoint=https://127.0.0.1:10000/devstoreaccount1;",
            }),
            clock);

        Assert.True(issuer.IsAvailable);
        Assert.Equal("https://127.0.0.1:10000", issuer.UploadOrigin);
        var uri = await issuer.CreateUploadGrantAsync("uploads/user-1/video-2", expiresAtUtc, Ct);

        Assert.Equal("/devstoreaccount1/files-content/uploads/user-1/video-2", uri.AbsolutePath);
        var query = ParseQuery(uri);
        Assert.Equal("c", query["sp"]);
        Assert.Equal("b", query["sr"]);
        Assert.Equal("https", query["spr"]);
        Assert.Equal("2026-12-03T12:45:00Z", query["se"]);
        Assert.False(query.ContainsKey("skoid"));
        Assert.False(string.IsNullOrWhiteSpace(query["sig"]));
    }

    [Fact]
    public async Task Local_azurite_connection_string_over_http_signs_cw_over_https_and_http_and_configures_cors_once()
    {
        var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var expiresAtUtc = now.UtcDateTime.AddMinutes(45);
        var clock = new FakeTimeProvider(now);
        var accountKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        var corsCalls = 0;
        using var issuer = new AzureBlobUploadGrantIssuer(
            Options.Create(new FileStorageOptions
            {
                Enabled = true,
                ContentContainer = "files-content",
                CredentialMode = "ConnectionString",
                ConnectionString = $"DefaultEndpointsProtocol=http;AccountName=devstoreaccount1;AccountKey={accountKey};BlobEndpoint=http://127.0.0.1:10000/devstoreaccount1;",
            }),
            clock,
            null,
            _ =>
            {
                corsCalls++;
                return Task.CompletedTask;
            });

        Assert.Equal("http://127.0.0.1:10000", issuer.UploadOrigin);
        var uri = await issuer.CreateUploadGrantAsync("uploads/user-1/video-local-1", expiresAtUtc, Ct);
        _ = await issuer.CreateUploadGrantAsync("uploads/user-1/video-local-2", expiresAtUtc, Ct);

        Assert.Equal(1, corsCalls);
        var query = ParseQuery(uri);
        Assert.Equal("cw", query["sp"]);
        Assert.Equal("b", query["sr"]);
        Assert.Equal("https,http", query["spr"]);
        Assert.Equal("2026-12-03T12:45:00Z", query["se"]);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(61)]
    public async Task Grant_expiry_must_be_in_the_future_and_at_most_one_hour(int minutesFromNow)
    {
        var now = new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var accountKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        using var issuer = new AzureBlobUploadGrantIssuer(
            Options.Create(new FileStorageOptions
            {
                Enabled = true,
                ContentContainer = "files-content",
                CredentialMode = "ConnectionString",
                ConnectionString = $"DefaultEndpointsProtocol=https;AccountName=devstoreaccount1;AccountKey={accountKey};BlobEndpoint=https://127.0.0.1:10000/devstoreaccount1;",
            }),
            clock);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            issuer.CreateUploadGrantAsync("uploads/user-1/video-3", now.UtcDateTime.AddMinutes(minutesFromNow), Ct));
    }

    private static Dictionary<string, string> ParseQuery(Uri uri) =>
        uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(pair => pair.Split('=', 2))
            .ToDictionary(parts => Uri.UnescapeDataString(parts[0]), parts => parts.Length > 1 ? Uri.UnescapeDataString(parts[1]) : "", StringComparer.Ordinal);
}
