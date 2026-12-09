using System.Security.Cryptography;
using System.Text;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.Extensions.DependencyInjection;
using StackExchange.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppDispatchPrivacyTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_hosts_use_the_same_recipient_lease_key_without_exposing_an_unkeyed_hash()
    {
        var prefix = $"whatsapp-lease-tests:{Guid.CreateVersion7():N}";
        await using var first = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        await using var second = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        var recipient = PhoneNumber.Create("+5493515550102").Value;
        var firstCoordinator = first.Services.GetRequiredService<IWhatsAppDispatchCoordinator>();
        var secondCoordinator = second.Services.GetRequiredService<IWhatsAppDispatchCoordinator>();
        var connection = first.Services.GetRequiredService<IConnectionMultiplexer>();

        RedisKey firstKey;
        await using (await firstCoordinator.AcquireAsync(recipient, Ct))
        {
            firstKey = await ReadLeaseKeyAsync(connection, prefix);
        }
        Assert.True(await connection.GetDatabase().KeyDeleteAsync(firstKey));

        await using (await secondCoordinator.AcquireAsync(recipient, Ct))
        {
            Assert.Equal(firstKey, await ReadLeaseKeyAsync(connection, prefix));
        }

        var legacyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(recipient.Value)));
        Assert.DoesNotContain(recipient.Value, firstKey.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(legacyHash, firstKey.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<RedisKey> ReadLeaseKeyAsync(IConnectionMultiplexer connection, string prefix)
    {
        var server = connection.GetServer(connection.GetEndPoints().Single());
        List<RedisKey> keys = [];
        await foreach (var key in server.KeysAsync(connection.GetDatabase().Database, $"{prefix}:v1:{{whatsapp:dispatch:*}}:lease")
            .WithCancellation(Ct))
        {
            keys.Add(key);
        }
        return Assert.Single(keys);
    }
}
