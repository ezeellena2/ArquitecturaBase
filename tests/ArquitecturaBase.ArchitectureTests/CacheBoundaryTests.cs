using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.ArchitectureTests.Support;
using Microsoft.AspNetCore.Http;
using StackExchange.Redis;

namespace ArquitecturaBase.ArchitectureTests;

public sealed partial class CacheBoundaryTests
{
    private const string Adapter = "ArquitecturaBase.Infrastructure.Caching.RedisCache";
    private const string Registration = "ArquitecturaBase.Infrastructure.Caching.CachingRegistration";
    private const string KeyType = "ArquitecturaBase.Infrastructure.Caching.RedisCacheKey";
    private static readonly Assembly[] Scanned =
        [Assembly.Load("ArquitecturaBase.Application"), Assembly.Load("ArquitecturaBase.Infrastructure"), Assembly.Load("ArquitecturaBase.Api")];
    private static readonly Type[] RequestDependencies =
        [typeof(ICurrentUser), typeof(IRequestInfo), typeof(IPermissionService), typeof(IHttpContextAccessor)];
    private static readonly HashSet<string> SensitivePropertyNames = new(StringComparer.OrdinalIgnoreCase)
        { "FirstName", "LastName", "Street", "FiscalAddress", "Email", "Phone", "Password", "ApiKey", "PrivateKey", "Token", "Sign" };

    [Fact]
    public void Only_the_cache_adapter_and_its_registration_use_the_Redis_client()
    {
        var owners = ClientOwners(Scanned.SelectMany(CallSites.TypeUses));
        Assert.Equal(new[] { Registration, Adapter }.Order(StringComparer.Ordinal), owners);
        Assert.Contains(typeof(DirectRedisWriter).FullName!, ClientOwners(CallSites.TypeUses(typeof(CacheBoundaryTests).Assembly)));
    }

    [Fact]
    public void Only_the_cache_adapter_writes_values_to_Redis()
    {
        var writers = Writers(Scanned.SelectMany(CallSites.Calls));
        Assert.Equal([Adapter], writers);
        Assert.Contains(typeof(DirectRedisWriter).FullName!, Writers(CallSites.Calls(typeof(CacheBoundaryTests).Assembly)));
    }

    [Fact]
    public void Application_data_caching_cannot_register_a_local_or_hybrid_provider()
    {
        var calls = Scanned.SelectMany(CallSites.Calls).ToArray();
        Assert.Contains(calls, call => call.Owner == Registration && call.Method == "AddRedisClient");
        Assert.DoesNotContain(calls, call => call.Method is "AddMemoryCache" or "AddDistributedMemoryCache" or "AddHybridCache");
        Assert.DoesNotContain(Scanned.SelectMany(assembly => assembly.GetReferencedAssemblies()),
            reference => reference.Name == "Microsoft.Extensions.Caching.Hybrid");
    }

    [Fact]
    public void Static_data_cache_keys_include_their_own_contract_version_suffix()
    {
        var unversioned = Scanned.SelectMany(assembly => CallSites.StaticFieldsReadInMethodsCalling(assembly,
                Adapter, "GetOrCreateInOwnScopeAsync", "RemoveAsync")
            .Where(field => field.Type == KeyType)
            .Select(field => (Field: field, Key: ReadKey(assembly, field))))
            .Where(entry => !ContractVersionSuffix().IsMatch(entry.Key))
            .Select(entry => entry.Field.DeclaringType + "." + entry.Field.Name);

        Assert.Empty(unversioned);
    }

    [Fact]
    public void The_version_check_detects_a_static_key_without_a_suffix_and_accepts_a_versioned_key()
    {
        var type = typeof(CacheKeyVersionControl);
        var fields = CallSites.StaticFieldsReadInMethodsCalling(type.Assembly, type.FullName!, "Read")
            .Where(field => field.DeclaringType == type.FullName)
            .ToArray();

        Assert.Equal([nameof(CacheKeyVersionControl.Unversioned)], fields
            .Where(field => !ContractVersionSuffix().IsMatch(ReadKey(type.Assembly, field))).Select(field => field.Name));
        Assert.Equal([nameof(CacheKeyVersionControl.Versioned)], fields
            .Where(field => ContractVersionSuffix().IsMatch(ReadKey(type.Assembly, field))).Select(field => field.Name));
    }

    [Fact]
    public void Readers_used_by_shared_cache_factories_are_independent_of_the_request()
    {
        Assert.Empty(ReadersUsingRequestContext(Scanned, Adapter, "GetOrCreateInOwnScopeAsync"));

        var control = typeof(CacheReaderControls);
        Assert.Equal([typeof(CacheReaderWithRequest).FullName],
            ReadersUsingRequestContext([control.Assembly], control.FullName!, nameof(CacheReaderControls.Register)));
    }

    [Fact]
    public void Cache_key_owners_do_not_hash_identifiers_without_a_secret()
    {
        Assert.Empty(PlainHashKeyOwners(Scanned.SelectMany(CallSites.Calls), KeyType));

        var controls = CallSites.Calls(typeof(CacheBoundaryTests).Assembly);
        Assert.Equal([typeof(PlainIdentifierHashControl).FullName], PlainHashKeyOwners(controls, typeof(IdentifierKeyControl).FullName!));
    }

    [Fact]
    public void Cache_payloads_do_not_expose_personal_data_or_credentials_in_the_clear()
    {
        Assert.Empty(SensitiveCacheProperties(Scanned, Adapter, "GetOrCreateInOwnScopeAsync"));

        var control = typeof(CachePayloadControls);
        var forbidden = SensitiveCacheProperties([control.Assembly], control.FullName!, nameof(CachePayloadControls.Store));
        Assert.Equal([typeof(PlainPersonControl).FullName + ".FirstName", typeof(PlainTicketControl).FullName + ".Token"], forbidden);
    }

    private static string[] PlainHashKeyOwners(IEnumerable<CallSites.Call> calls, string keyType)
    {
        var source = calls.ToArray();
        var keyOwners = source.Where(call => call.DeclaringType == keyType && call.Method == ".ctor")
            .Select(call => call.Owner).ToHashSet(StringComparer.Ordinal);
        return [.. source.Where(call => call.DeclaringType == typeof(SHA256).FullName && call.Method == nameof(SHA256.HashData)
                && keyOwners.Contains(call.Owner)).Select(call => call.Owner).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    private static string[] SensitiveCacheProperties(Assembly[] assemblies, string declaringType, string method)
    {
        var types = assemblies.SelectMany(assembly => assembly.GetTypes()).ToLookup(IlName, StringComparer.Ordinal);
        var arguments = assemblies.SelectMany(assembly => CallSites.GenericArgumentTypes(assembly, declaringType, method, 2));
        var pending = new Queue<Type>(arguments.SelectMany(argument => types[argument]));
        var inspected = new HashSet<Type>();
        var violations = new HashSet<string>(StringComparer.Ordinal);

        while (pending.TryDequeue(out var type))
        {
            if (!inspected.Add(type)) continue;
            if (type.HasElementType) pending.Enqueue(type.GetElementType()!);
            foreach (var argument in type.GetGenericArguments()) pending.Enqueue(argument);
            if (!assemblies.Contains(type.Assembly)) continue;

            foreach (var property in type.GetProperties(BindingFlags.Instance | BindingFlags.Public))
            {
                if (SensitivePropertyNames.Contains(property.Name)) violations.Add(type.FullName + "." + property.Name);
                pending.Enqueue(property.PropertyType);
            }
        }

        return [.. violations.Order(StringComparer.Ordinal)];
    }

    private static string[] ReadersUsingRequestContext(Assembly[] assemblies, string declaringType, string method)
    {
        var readerNames = assemblies.SelectMany(assembly => CallSites.GenericFirstArguments(assembly, declaringType, method))
            .ToHashSet(StringComparer.Ordinal);
        var types = assemblies.SelectMany(assembly => assembly.GetTypes()).ToArray();
        var registeredReaders = types.Where(type => readerNames.Contains(IlName(type))).ToArray();
        var readerImplementations = types.Where(type => registeredReaders.Any(reader => reader.IsAssignableFrom(type))).ToArray();
        var readerOwners = readerImplementations.Select(IlName).ToHashSet(StringComparer.Ordinal);
        var prohibitedTypes = RequestDependencies.Select(IlName).ToHashSet(StringComparer.Ordinal);

        var constructorViolations = readerImplementations.Where(type => type
            .GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .SelectMany(constructor => constructor.GetParameters()).Any(parameter => RequestDependencies.Contains(parameter.ParameterType)))
            .Select(IlName);
        var usageViolations = assemblies.SelectMany(CallSites.TypeUses)
            .Where(use => readerOwners.Contains(use.Owner) && prohibitedTypes.Contains(use.Type)).Select(use => use.Owner);

        return [.. constructorViolations.Concat(usageViolations).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    private static string IlName(Type type) => type.FullName!.Replace('+', '/');

    private static string ReadKey(Assembly assembly, CallSites.StaticFieldRead field)
    {
        var declaringType = assembly.GetType(field.DeclaringType.Replace('/', '+'), throwOnError: true)!;
        var value = declaringType.GetField(field.Name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
            .GetValue(null)!;
        return (string)value.GetType().GetProperty("Value")!.GetValue(value)!;
    }

    [GeneratedRegex(":v[0-9]+\\z")]
    private static partial Regex ContractVersionSuffix();

    private static string[] ClientOwners(IEnumerable<CallSites.TypeUse> uses) =>
        [.. uses.Where(use => use.Type.StartsWith("StackExchange.Redis.", StringComparison.Ordinal))
            .Select(use => use.Owner).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    private static string[] Writers(IEnumerable<CallSites.Call> calls) =>
        [.. calls.Where(call => call.DeclaringType.StartsWith("StackExchange.Redis.", StringComparison.Ordinal)
                && call.Method is "StringSetAsync" or "ScriptEvaluateAsync")
            .Select(call => call.Owner).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
}

// Control only: its IL must be detected; it is never executed.
file static class DirectRedisWriter
{
    public static Task<bool> Write(IConnectionMultiplexer connection) =>
        connection.GetDatabase().StringSetAsync("control", "value");
}

file static class CacheKeyVersionControl
{
    public static readonly Key Unversioned = new("control:v1:details");
    public static readonly Key Versioned = new("control:details:v2");

    public static string[] ReadKeys() => [Read(Unversioned), Read(Versioned)];

    private static string Read(Key key) => key.Value;

    public sealed record Key(string Value);
}

file static class CacheReaderControls
{
    public static void RegisterReaders()
    {
        Register<CacheReaderWithRequest>();
        Register<CacheReaderWithoutRequest>();
    }

    internal static void Register<TReader>() { }
}

file sealed class CacheReaderWithRequest(ICurrentUser user)
{
    public Guid? Read() => user.UserId;
}

file sealed class CacheReaderWithoutRequest
{
    public static int Read() => 0;
}

file sealed record IdentifierKeyControl(string Value);

file static class PlainIdentifierHashControl
{
    public static IdentifierKeyControl Create(byte[] identifier) => new(Convert.ToHexString(SHA256.HashData(identifier)));
}

file static class SecretIdentifierHashControl
{
    public static IdentifierKeyControl Create(byte[] secret, byte[] identifier) => new(Convert.ToHexString(HMACSHA256.HashData(secret, identifier)));
}

file static class CachePayloadControls
{
    public static void Examples()
    {
        Store<int, int, PayloadControl<PlainPersonControl>>();
        Store<int, int, PayloadControl<PlainTicketControl>>();
        Store<int, int, PayloadControl<EncryptedPayloadControl>>();
    }

    internal static void Store<TReader, TState, TValue>() { }
}

file sealed record PayloadControl<T>(T Value);
file sealed record PlainPersonControl(string FirstName);
file sealed record PlainTicketControl(string Token);
file sealed record EncryptedPayloadControl(string Ciphertext);
