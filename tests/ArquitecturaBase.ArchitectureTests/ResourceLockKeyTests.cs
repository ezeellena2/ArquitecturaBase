using System.Reflection;
using ArquitecturaBase.ArchitectureTests.Support;
using Mono.Cecil;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// R8, locks por recurso (paso 16 de la revisión integral del 12/12): un pg_advisory_xact_lock se toma por el recurso que
/// cambia. Una clave sin recurso (una propiedad o un campo de un tipo de claves, no un método con el id) pone en fila a todo
/// el sistema, así que cada una se declara con su motivo, y sólo la alcanzan, a través de cualquier ayudante, los casos de
/// uso declarados. Una lectura nunca la alcanza. <see cref="Modules.BusinessForms.AdvisoryLockKeysTests"/> mira sólo
/// llamadas directas; ésta sigue el recorrido entero, como el lock global que tomaba el borrado de opciones (A5). Quien sólo
/// lee lo que la clave protege la comparte (pg_advisory_xact_lock_shared): espera a quien la toma para cambiarlo, pero no a
/// otro lector, así que no cuenta (AB-360).
/// </summary>
public sealed class ResourceLockKeyTests
{
    private const string CoreKeys = "ArquitecturaBase.Infrastructure.Persistence.Extensions.AdvisoryLockKeys";
    // Lo que toma una clave, por el nombre del método de AdvisoryLockExtensions que llama el recorrido.
    private const string SharedMode = "(shared)";
    private const string ExclusiveMode = "(exclusive)";
    private static readonly Assembly Application = Assembly.Load("ArquitecturaBase.Application");
    private static readonly Assembly Infrastructure = Assembly.Load("ArquitecturaBase.Infrastructure");

    // Los casos de uso que leen empiezan así: ninguno toma un lock sin recurso.
    private static readonly string[] ReadVerbs = ["Get", "List", "Find", "Count", "Search", "Exists", "Read", "Export", "Describe"];

    [Fact]
    public void A_key_without_a_resource_is_found_and_a_key_built_from_an_id_is_not()
    {
        Assert.Equal(["control:everything"], GlobalKeys([typeof(ControlLockKeys)]).Select(key => key.Text));
    }

    [Fact]
    public void A_path_that_only_shares_a_key_is_not_a_taker_and_one_that_also_takes_a_lock_alone_is()
    {
        var keys = GlobalKeys([typeof(ControlLockKeys)]).ToDictionary(key => key.Member, key => key.Text, StringComparer.Ordinal);

        var takers = ExclusiveTakers(typeof(ResourceLockKeyTests).Assembly, keys)
            .Where(taker => taker.Owner == typeof(ControlLockTakers).FullName)
            .Select(taker => $"{taker.Method} {taker.Member}").Order(StringComparer.Ordinal);

        Assert.Equal(["ShareAndTakeAnother control:everything", "TakeAlone control:everything"], takers);
    }

    [Fact]
    public void Every_lock_key_without_a_resource_is_a_declared_global_invariant()
    {
        var found = GlobalKeys(KeyTypes()).Select(key => key.Text).Order(StringComparer.Ordinal).ToArray();
        var declared = GlobalLockTable.Locks.Keys.Order(StringComparer.Ordinal).ToArray();

        Assert.True(found.SequenceEqual(declared, StringComparer.Ordinal),
            $"Global lock keys:{Environment.NewLine}{string.Join(Environment.NewLine, found)}");
    }

    [Fact]
    public void Only_the_declared_use_cases_reach_a_global_lock_and_no_read_does()
    {
        var reached = UseCasesReachingGlobalLocks();
        var found = reached.SelectMany(pair => pair.Value.Select(useCase => $"{pair.Key} ← {useCase}")).ToHashSet(StringComparer.Ordinal);
        var reads = reached.SelectMany(pair => pair.Value.Where(IsRead).Select(useCase => $"{pair.Key} ← {useCase}")).ToArray();
        // Lo declarado de una clave que ya no existe (su módulo se quitó) no se exige.
        var keys = GlobalKeys(KeyTypes()).Select(key => key.Text).ToHashSet(StringComparer.Ordinal);
        var declared = GlobalLockTable.UseCases.Concat(GlobalLockTable.Debt.Keys)
            .Where(entry => keys.Contains(entry[..entry.IndexOf(" ← ", StringComparison.Ordinal)]))
            .ToHashSet(StringComparer.Ordinal);

        Assert.True(reads.Length == 0, $"A read takes a lock of the whole system:{Environment.NewLine}{string.Join(Environment.NewLine, reads)}");
        var unexpected = found.Except(declared).Order(StringComparer.Ordinal).ToArray();
        Assert.True(unexpected.Length == 0, "These use cases reach a lock of the whole system; lock the resource they change, or declare "
            + $"them with the key's reason in GlobalLockUseCases:{Environment.NewLine}{string.Join(Environment.NewLine, unexpected)}");
        var gone = declared.Except(found).Order(StringComparer.Ordinal).ToArray();
        Assert.True(gone.Length == 0, "They no longer reach it; take them out of GlobalLockUseCases or GlobalLockDebt:"
            + $"{Environment.NewLine}{string.Join(Environment.NewLine, gone)}");
    }

    private static bool IsRead(string useCase)
    {
        var method = useCase[(useCase.LastIndexOf('.') + 1)..];
        return ReadVerbs.Any(verb => method.StartsWith(verb, StringComparison.Ordinal));
    }

    private static IEnumerable<Type> KeyTypes() =>
        new[] { CoreKeys }.Concat(ModuleTestContributions.All.SelectMany(contribution => contribution.LockOwners))
            .Select(name => Infrastructure.GetType(name, throwOnError: true)!);

    private sealed record GlobalKey(string Text, string Member);

    // Una clave sin recurso: una propiedad o un campo estático de texto, o un método sin parámetros. El texto ES el lock.
    private static IReadOnlyList<GlobalKey> GlobalKeys(IEnumerable<Type> keyTypes)
    {
        const BindingFlags Static = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        return
        [
            .. keyTypes.SelectMany(type => type.GetProperties(Static)
                    .Where(property => property.PropertyType == typeof(string))
                    .Select(property => new GlobalKey((string)property.GetValue(null)!, IlName(type) + "::" + property.GetMethod!.Name))
                .Concat(type.GetFields(Static)
                    .Where(field => field.FieldType == typeof(string))
                    .Select(field => new GlobalKey((string)field.GetValue(null)!, IlName(type) + "::" + field.Name)))
                .Concat(type.GetMethods(Static)
                    .Where(method => method.ReturnType == typeof(string) && method.GetParameters().Length == 0 && !method.IsSpecialName)
                    .Select(method => new GlobalKey((string)method.Invoke(null, null)!, IlName(type) + "::" + method.Name)))),
        ];
    }

    // Lock sin recurso → los casos de uso (un método de un contrato de Interfaces/Services o Interfaces/Channels) que lo
    // alcanzan por cualquier camino. Quien lo toma en Infrastructure se sube al contrato de Application que implementa; si no
    // implementa ninguno, es su propio punto de entrada (el seed, un trabajo de fondo).
    private static Dictionary<string, SortedSet<string>> UseCasesReachingGlobalLocks()
    {
        var keys = GlobalKeys(KeyTypes()).ToDictionary(key => key.Member, key => key.Text, StringComparer.Ordinal);
        var takers = ExclusiveTakers(Infrastructure, keys);
        var calls = CallSites.ProjectCallsOnPublicPaths(Application);
        var result = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);

        foreach (var lockText in keys.Values.Distinct(StringComparer.Ordinal))
        {
            var reached = new HashSet<(string Owner, string Method)>();
            var entryPoints = new SortedSet<string>(StringComparer.Ordinal);
            // El getter que define la clave no la toma: sólo la escribe.
            foreach (var taker in takers.Where(taker => taker.Member == lockText && !keys.ContainsKey(taker.Owner + "::" + taker.Method)))
            {
                var contracts = ContractsOf(Infrastructure, taker.Owner, taker.Method).ToArray();
                if (contracts.Length == 0)
                {
                    entryPoints.Add($"{taker.Owner}.{taker.Method}");
                }

                reached.UnionWith(contracts);
            }

            bool grew;
            do
            {
                grew = false;
                foreach (var call in calls)
                {
                    if (reached.Contains((call.DeclaringType, call.Called)) && reached.Add((call.Owner, call.Method)))
                    {
                        grew = true;
                        foreach (var contract in ContractsOf(Application, call.Owner, call.Method))
                        {
                            reached.Add(contract);
                        }
                    }
                }
            }
            while (grew);

            entryPoints.UnionWith(reached.Where(path => IsUseCase(path.Owner, path.Method)).Select(path => $"{path.Owner}.{path.Method}"));
            if (entryPoints.Count > 0)
            {
                result[lockText] = entryPoints;
            }
        }

        return result;
    }

    // Los recorridos públicos que leen una clave sin recurso (miembro → texto), salvo el que sólo la comparte: llama a
    // AcquireSharedAdvisoryLocksAsync y nunca a AcquireAdvisoryLocksAsync ni a TryAcquireAdvisoryLockAsync. Uno que también toma
    // otra clave sola cuenta, porque no se sabe cuál es cuál.
    private static IReadOnlyList<CallSites.MemberRead> ExclusiveTakers(Assembly assembly, IReadOnlyDictionary<string, string> keys)
    {
        var texts = keys.Values.ToHashSet(StringComparer.Ordinal);
        var reads = CallSites.MembersReadOnPublicPaths(assembly, operand => operand switch
        {
            MethodReference { Name: "AcquireSharedAdvisoryLocksAsync" } => SharedMode,
            MethodReference { Name: "AcquireAdvisoryLocksAsync" or "TryAcquireAdvisoryLockAsync" } => ExclusiveMode,
            FieldReference or MethodReference when operand is MemberReference { DeclaringType: { } owner } member
                && keys.TryGetValue(owner.GetElementType().FullName + "::" + member.Name, out var text) => text,
            string literal when texts.Contains(literal) => literal,
            _ => null,
        });
        var onlyShared = reads.GroupBy(read => (read.Owner, read.Method))
            .Where(path => path.Any(read => read.Member == SharedMode) && path.All(read => read.Member != ExclusiveMode))
            .Select(path => path.Key)
            .ToHashSet();
        return [.. reads.Where(read => texts.Contains(read.Member) && !onlyShared.Contains((read.Owner, read.Method)))];
    }

    // Los métodos de interfaz de Application que implementa ese método de ese tipo.
    private static IEnumerable<(string Owner, string Method)> ContractsOf(Assembly assembly, string owner, string method)
    {
        if (assembly.GetType(owner.Replace('/', '+')) is not { IsInterface: false } type)
        {
            return [];
        }

        return type.GetInterfaces()
            .Where(contract => contract.Assembly == Application)
            .SelectMany(contract =>
            {
                var map = type.GetInterfaceMap(contract);
                return map.TargetMethods.Select((target, index) => (target, index))
                    .Where(pair => pair.target.Name == method)
                    .Select(pair => (IlName(contract), map.InterfaceMethods[pair.index].Name));
            });
    }

    private static bool IsUseCase(string owner, string method) =>
        Application.GetType(owner.Replace('/', '+'))?.GetInterfaces().Any(contract =>
            contract.Namespace is { } space && (space.EndsWith(".Interfaces.Services", StringComparison.Ordinal)
                || space.EndsWith(".Interfaces.Channels", StringComparison.Ordinal))
            && contract.GetMethods().Any(candidate => candidate.Name == method)) == true;

    private static string IlName(Type type) => type.IsGenericType
        ? type.GetGenericTypeDefinition().FullName!.Replace('+', '/')
        : type.FullName!.Replace('+', '/');
}

// Las claves sin recurso y quién las alcanza: las del núcleo acá, las de cada módulo en su aporte.
internal static class GlobalLockTable
{
    private const string Services = "ArquitecturaBase.Application.Services.";

    private static readonly Dictionary<string, string> CoreLocks = new(StringComparer.Ordinal)
    {
        ["seed:database"] = "El seed de las réplicas que arrancan juntas: uno para toda la base.",
        ["users:admins"] = "Desactivar, borrar o sacarle el rol Admin a una cuenta cuenta los administradores activos de todo el sistema.",
        ["identity-retention:run"] = "Una sola corrida de la retención de los datos del ingreso a la vez, en todas las copias (N16).",
        ["delivery-retention:expired"] = "Una sola purga de las entregas vencidas a la vez.",
    };

    private static readonly string[] CoreUseCases =
    [
        "seed:database ← ArquitecturaBase.Infrastructure.Persistence.Seed.DatabaseSeeder.SeedAsync",
        .. GlobalLockUse.Of("users:admins", Services + "Users.",
            "UserAccessService.DeleteUserAsync", "UserAccessService.SetUserActiveAsync", "UserAdministrationService.UpdateUserAsync"),
        .. GlobalLockUse.Of("identity-retention:run", Services + "Auth.",
            "IdentityRetentionService.PruneSessionsTrancheAsync", "IdentityRetentionService.PurgeBatchAsync"),
        .. GlobalLockUse.Of("delivery-retention:expired", Services + "Delivery.", "DeliveryQueueService.PurgeExpiredAsync"),
    ];

    public static IReadOnlyDictionary<string, string> Locks { get; } =
        CoreLocks.Concat(ModuleTestContributions.All.SelectMany(contribution => contribution.GlobalLocks))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

    public static IReadOnlyCollection<string> UseCases { get; } =
        [.. CoreUseCases, .. ModuleTestContributions.All.SelectMany(contribution => contribution.GlobalLockUseCases)];

    public static IReadOnlyDictionary<string, string> Debt { get; } =
        ModuleTestContributions.All.SelectMany(contribution => contribution.GlobalLockDebt)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
}

// Control only: one key built from the id of its resource and one for the whole system.
file static class ControlLockKeys
{
    public static string Everything => "control:everything";

    public static string Resource(Guid id) => $"control:resource:{id:N}";
}

// Control only, never executed: who takes the key of the whole system alone, who only shares it, and who shares it but also
// takes another key alone.
file static class ControlLockTakers
{
    public static Task TakeAlone() => ControlAdvisoryLocks.AcquireAdvisoryLocksAsync([ControlLockKeys.Everything]);

    public static Task Share() => ControlAdvisoryLocks.AcquireSharedAdvisoryLocksAsync([ControlLockKeys.Everything]);

    public static Task ShareAndTakeAnother() => Task.WhenAll(
        ControlAdvisoryLocks.AcquireSharedAdvisoryLocksAsync([ControlLockKeys.Everything]),
        ControlAdvisoryLocks.AcquireAdvisoryLocksAsync([ControlLockKeys.Resource(Guid.Empty)]));
}

file static class ControlAdvisoryLocks
{
    public static Task AcquireAdvisoryLocksAsync(IEnumerable<string> keys) => Task.FromResult(keys);

    public static Task AcquireSharedAdvisoryLocksAsync(IEnumerable<string> keys) => Task.FromResult(keys);
}
