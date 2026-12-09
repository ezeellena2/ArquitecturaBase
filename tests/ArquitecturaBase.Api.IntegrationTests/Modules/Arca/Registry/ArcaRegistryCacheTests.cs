using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Arca;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Registry;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Registry;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Registry;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Domain.Results;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Registry;

[Collection(ApiTestGroup.Name)]
public sealed class ArcaRegistryCacheTests(ApiFactory factory)
{
    private const string Cuit = "27000000005";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_hosts_share_one_soap_lookup_without_storing_the_identifier_or_person_in_plaintext()
    {
        var prefix = $"arca-cache-tests:{Guid.CreateVersion7():N}";
        await using var firstHost = WithRegistry(prefix);
        await using var secondHost = WithRegistry(prefix);
        var firstArca = firstHost.Services.GetRequiredService<FakeArca>();
        var secondArca = secondHost.Services.GetRequiredService<FakeArca>();
        firstArca.Person = new FakeArcaPerson(null, "Juana", "Pérez", "San Martín 10", "Rosario", "SANTA FE", [], true, []);
        var connectionId = Guid.CreateVersion7();

        var first = (await firstHost.Services.GetRequiredService<IArcaRegistryCache>().FindPersonAsync(connectionId, Cuit, isBackground: false, Ct)).Value;
        var second = (await secondHost.Services.GetRequiredService<IArcaRegistryCache>().FindPersonAsync(connectionId, Cuit, isBackground: false, Ct)).Value;
        Assert.Equal(ArcaServiceCheckStatus.Ready, second.Status);
        Assert.Equal("Juana", second.Value?.FirstName);
        Assert.Equal("Pérez", second.Value?.LastName);
        Assert.Equal("San Martín 10", second.Value?.FiscalAddress?.Street);
        Assert.Equivalent(first.Value, second.Value);
        Assert.Equal(1, firstArca.Calls("getPersona_v2", FakeArca.RegistryService));
        Assert.Equal(0, secondArca.Calls("getPersona_v2", FakeArca.RegistryService));

        var connection = firstHost.Services.GetRequiredService<IConnectionMultiplexer>();
        var key = Assert.Single(await CacheKeysAsync(connection, prefix));
        var payload = (string?)await connection.GetDatabase().StringGetAsync(key);
        Assert.False(string.IsNullOrEmpty(payload));
        var clearIdentifierHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Cuit)));
        Assert.DoesNotContain(Cuit, key.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain(clearIdentifierHash, key.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Cuit, payload, StringComparison.Ordinal);
        Assert.DoesNotContain("Juana", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("Rosario", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("FiscalAddress", payload, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_damaged_or_transplanted_envelope_cannot_supply_registry_data(bool transplant)
    {
        var prefix = $"arca-cache-tests:{Guid.CreateVersion7():N}";
        await using var host = WithRegistry(prefix);
        var cache = host.Services.GetRequiredService<IArcaRegistryCache>();
        var arca = host.Services.GetRequiredService<FakeArca>();
        var connection = host.Services.GetRequiredService<IConnectionMultiplexer>();
        var database = connection.GetDatabase();
        var original = Guid.CreateVersion7();
        arca.Person = FakeArca.Company with { BusinessName = "Original SA" };
        Assert.Equal("Original SA", (await cache.FindPersonAsync(original, Cuit, isBackground: false, Ct)).Value.Value?.LegalName);
        var originalKey = Assert.Single(await CacheKeysAsync(connection, prefix));
        var payload = (string)(await database.StringGetAsync(originalKey))!;

        var target = transplant ? Guid.CreateVersion7() : original;
        var targetKey = originalKey;
        if (transplant)
        {
            Assert.Equal("Original SA", (await cache.FindPersonAsync(target, Cuit, isBackground: false, Ct)).Value.Value?.LegalName);
            targetKey = Assert.Single(await CacheKeysAsync(connection, prefix), key => key != originalKey);
        }
        else
        {
            var root = JsonNode.Parse(payload)!;
            var envelope = root["Value"]?["Value"];
            var encrypted = envelope?["Ciphertext"];
            Assert.True(encrypted is not null, "The Redis payload must contain the protected registry envelope.");
            var parts = encrypted.GetValue<string>().Split('.');
            var ciphertext = Convert.FromBase64String(parts[^1]);
            ciphertext[0] ^= 1;
            parts[^1] = Convert.ToBase64String(ciphertext);
            envelope!["Ciphertext"] = string.Join('.', parts);
            payload = root.ToJsonString();
        }
        Assert.True(await database.StringSetAsync(targetKey, payload, TimeSpan.FromMinutes(1)));

        var sourceCalls = arca.Calls("getPersona_v2", FakeArca.RegistryService);
        arca.Person = FakeArca.Company with { BusinessName = "Vigente SA" };
        var observed = (await cache.FindPersonAsync(target, Cuit, isBackground: false, Ct)).Value;

        Assert.Equal(ArcaServiceCheckStatus.Ready, observed.Status);
        Assert.Equal("Vigente SA", observed.Value?.LegalName);
        Assert.Equal(sourceCalls + 1, arca.Calls("getPersona_v2", FakeArca.RegistryService));
    }

    private WebApplicationFactory<Program> WithRegistry(string prefix) =>
        factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix)
            .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Scoped<IArcaRegistryLookup>(provider =>
                new TestRegistryLookup(provider.GetRequiredService<IArcaRegistryClient>())))));

    private sealed class TestRegistryLookup(IArcaRegistryClient client) : IArcaRegistryLookup
    {
        public async Task<Result<ArcaServiceReply<ArcaRegistryPerson>>> FindAsync(Guid connectionId, string cuit, bool isBackground,
            CancellationToken cancellationToken)
        {
            var certificate = new ArcaCertificateRef(connectionId, Guid.CreateVersion7(), "20000000060", ArcaEnvironment.Testing, "", "");
            var ticket = new ArcaTicketOutcome.Ready("test-token", "test-sign", DateTime.MaxValue);
            return await client.FindPersonAsync(certificate, ticket, cuit, cancellationToken);
        }
    }

    private static async Task<List<RedisKey>> CacheKeysAsync(IConnectionMultiplexer connection, string prefix)
    {
        var server = connection.GetServer(connection.GetEndPoints().Single());
        List<RedisKey> keys = [];
        await foreach (var key in server.KeysAsync(connection.GetDatabase().Database, $"{prefix}:v1:{{arca:registry:person:*}}:data")
            .WithCancellation(Ct))
        {
            keys.Add(key);
        }
        return keys;
    }
}
