using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.ArchitectureTests.Support;
using ArquitecturaBase.Domain.Results;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// Una sola forma de guardar (Etapa 1, decisión 0001): el límite transaccional lo abre el punto de entrada de un caso de
/// uso con IUnitOfWork.ExecuteInTransactionAsync, una vez por método público, y solo UnitOfWork abre, confirma, deshace y
/// guarda. Las reglas leen el IL de Application, Infrastructure y Api (llamadas, tipos nombrados y literales), no el texto
/// de las fuentes. Los ensamblados de tests no se miran: el arnés puede abrir transacciones para sostener una fila. La
/// única excepción con nombre es DatabaseSeeder, el seed de arranque (ADR 0001, enmienda del 2026-09-28). Un módulo
/// opcional suma sus claves de lock y sus excepciones con los ganchos de abajo, en la parte de esta clase que vive en su
/// carpeta <c>Modules/&lt;M&gt;</c>: sin el módulo, el compilador borra las llamadas.
/// </summary>
public sealed partial class TransactionBoundaryTests
{
    // Los tipos de Infrastructure son internos y van por nombre: cada regla afirma que el detector ve al dueño
    // permitido, así un nombre que quedó viejo hace fallar la regla en lugar de dejarla pasando en silencio.
    private const string UnitOfWorkImplementation = "ArquitecturaBase.Infrastructure.Persistence.UnitOfWork";
    private const string UnitOfWorkRegistration = "ArquitecturaBase.Infrastructure.Persistence.PersistenceRegistration";

    // El seed de arranque abre su propio límite: no es un caso de uso ni tiene contrato en Interfaces/Services, pero tiene
    // que ser atómico y ponerse en fila entre réplicas (ADR 0001, enmienda del 2026-09-28). Es la única excepción con nombre
    // a los puntos de entrada, y las dos reglas afirman que el detector lo ve, así no queda vieja si cambia de nombre.
    private const string SeedRunner = "ArquitecturaBase.Infrastructure.Persistence.Seed.DatabaseSeeder";
    private const string AdvisoryLockExtensions = "ArquitecturaBase.Infrastructure.Persistence.Extensions.AdvisoryLockExtensions";
    private const string AdvisoryLockKeys = "ArquitecturaBase.Infrastructure.Persistence.Extensions.AdvisoryLockKeys";

    // Del tipo, no de un texto: si IUnitOfWork cambia de nombre o de namespace, las reglas lo siguen buscando bien.
    private static readonly string UnitOfWorkContract = typeof(IUnitOfWork).FullName!;

    private static readonly Assembly Infrastructure = Assembly.Load("ArquitecturaBase.Infrastructure");

    private static readonly Assembly Application = Assembly.Load("ArquitecturaBase.Application");

    private static readonly Assembly[] Scanned =
    [
        Application,
        Infrastructure,
        Assembly.Load("ArquitecturaBase.Api"),
    ];

    // La clase concreta, que es interna, por nombre: si cambia, GetType lanza y fallan las reglas que la miran.
    private static readonly Type UnitOfWorkClass = Infrastructure.GetType(UnitOfWorkImplementation, throwOnError: true)!;

    private static readonly CallSites.Call[] Calls = [.. Scanned.SelectMany(assembly => CallSites.Calls(assembly))];

    private static readonly CallSites.Literal[] Literals = [.. Scanned.SelectMany(assembly => CallSites.Literals(assembly))];

    private static readonly CallSites.TypeUse[] TypeUses = [.. Scanned.SelectMany(assembly => CallSites.TypeUses(assembly))];

    private static readonly string[] SaveMethods = ["SaveChanges", "SaveChangesAsync"];

    private static readonly string[] TransactionApiTypes =
    [
        "Microsoft.EntityFrameworkCore.Infrastructure.DatabaseFacade",
        "Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions",
        "Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction",
        "System.Data.Common.DbTransaction",
    ];

    private static readonly string[] TransactionApiMethods =
    [
        "BeginTransaction", "BeginTransactionAsync", "UseTransaction", "UseTransactionAsync",
        "CommitTransaction", "CommitTransactionAsync", "RollbackTransaction", "RollbackTransactionAsync",
        "Commit", "CommitAsync", "Rollback", "RollbackAsync",
        "CreateSavepoint", "CreateSavepointAsync", "RollbackToSavepoint", "RollbackToSavepointAsync",
        "ReleaseSavepoint", "ReleaseSavepointAsync",
    ];

    private static readonly string[] LockKeyPrefixes =
    [
        "login-code:", "login-link:", "user-invitation:", "external-login:", "seed:", "users:", "delivery:", "delivery-retention:",
        "identity-retention:",
    ];

    private static readonly string[] BulkMethods = ["ExecuteUpdate", "ExecuteUpdateAsync", "ExecuteDelete", "ExecuteDeleteAsync"];


    [Fact]
    public void Only_use_case_entry_points_receive_the_unit_of_work()
    {
        var receivers = Receivers(Scanned.SelectMany(assembly => assembly.GetTypes()));

        // Si la regla no encontrara a nadie, pasaría en silencio.
        Assert.NotEmpty(receivers);

        // Caso de control de la clase concreta: en src no hay (ni puede haber) un receptor legítimo, porque los puntos de
        // entrada viven en Application y no la ven. Se arma uno en memoria y el detector tiene que verlo.
        var concreteReceiver = TypeReceiving(UnitOfWorkClass);
        Assert.Equal([concreteReceiver], Receivers([concreteReceiver]));

        // La excepción del seed se afirma: si DatabaseSeeder dejara de recibir la unidad de trabajo o cambiara de nombre,
        // falla acá en lugar de quedar permitida en silencio.
        Assert.Contains(SeedRunner, receivers.Select(type => type.FullName));

        Assert.Empty(receivers
            .Where(type => !UseCaseEntryPoints.Contains(type) && type.FullName != SeedRunner)
            .Select(type => type.FullName));
    }

    [Fact]
    public void Only_use_case_entry_points_run_a_unit_of_work()
    {
        // También caza un service locator (GetRequiredService<IUnitOfWork>()) en Infrastructure o en Api. Llamar por la
        // clase concreta lo caza Only_the_registration_names_the_concrete_unit_of_work.
        var callers = UnitOfWorkRunners();

        // Si el detector no viera a nadie, la regla pasaría en silencio.
        Assert.NotEmpty(callers);

        // La excepción del seed se afirma, como en la regla anterior.
        Assert.Contains(SeedRunner, callers);

        var violations = callers.Where(owner => !UseCaseEntryPoints.Contains(Scanned, owner) && owner != SeedRunner);

        Assert.Empty(violations);
    }

    [Fact]
    public void Each_public_method_of_an_entry_point_runs_one_unit_of_work_at_most()
    {
        // Un solo límite por método público (ADR 0001). Por la regla anterior, solo los puntos de entrada, con los que suma
        // un módulo en AdditionalUseCaseEntryPoints, y el seed llaman a ExecuteInTransactionAsync: se cuenta el recorrido de
        // sus métodos públicos, con los métodos propios que llaman, las lambdas (la de OperationLog.RunAsync) y las
        // máquinas de estado. Un límite dentro del trabajo de otro también suma: anidarlo lanza.
        var paths = BoundaryPaths(Scanned);

        // Caso de control, al pie de este archivo: Boundaries abre un límite desde una lambda async, dos al llamar dos veces
        // a un privado que lo abre y dos al anidarlos. Si el detector no siguiera las lambdas, las máquinas de estado o los
        // métodos privados, contaría de menos y la regla pasaría en silencio.
        Assert.Equal(
            ["NestedAsync: 2", "OnceAsync: 1", "TwiceAsync: 2"],
            BoundaryPaths([typeof(TransactionBoundaryTests).Assembly])
                .Where(path => path.Owner == typeof(Boundaries).FullName)
                .Select(path => $"{path.Method}: {path.Count}")
                .Order(StringComparer.Ordinal));

        // Quien abre un límite tiene que aparecer, el seed también: si no, ese límite quedaría fuera de todo recorrido.
        Assert.Empty(UnitOfWorkRunners().Except(paths.Select(path => path.Owner), StringComparer.Ordinal));

        // El mensaje lleva el nombre entero: Assert.Empty corta cada elemento y se perderían el método y la cuenta.
        var violations = paths.Where(path => path.Count > 1).Select(path => $"{path.Owner}.{path.Method}: {path.Count}").ToArray();

        Assert.True(violations.Length == 0, "Run a single unit of work per public method: " + string.Join(", ", violations));
    }

    [Fact]
    public void Only_declared_step_coordinators_run_several_units_of_work_without_a_boundary_of_their_own()
    {
        // ADR 0001, enmienda del 2026-12-06 (AB-266). La regla anterior cuenta los límites propios, no los ajenos: un tipo de
        // Application sin límite que corre en orden los de otro (sus pasos), con Jira, la IA o Meta entre uno y otro, pasaba sin
        // que nadie lo viera. Es un coordinador de pasos, y sólo pueden serlo los que declara su módulo. Un límite ajeno es el
        // método de un contrato cuya implementación abre uno en su recorrido, propio o, a su vez, ajeno: el reintento del webhook,
        // que corre el guardado en otro scope, también cuenta.
        List<string> declared = [];
        AddModuleStepCoordinators(declared);

        var coordinators = StepCoordinators(Scanned, Application);

        // Caso de control, al pie de este archivo: Coordinator corre los dos pasos de ControlSteps y OneStep, uno solo. Si el
        // detector no siguiera los contratos de los pasos, no vería a Coordinator y la regla pasaría en silencio; si contara un paso
        // solo, OneStep (que delega como un controller) aparecería.
        var tests = typeof(TransactionBoundaryTests).Assembly;
        Assert.Equal([typeof(Coordinator).FullName!], StepCoordinators([tests], tests));

        // Cada declarado tiene que existir: un nombre viejo falla. Puede no aparecer, porque sus pasos pueden ser de un módulo que no
        // está (la emisión sin ARCA, el documento sin Formularios), y la regla tiene que pasar con y sin módulos.
        Assert.All(declared, coordinator => Assert.NotNull(Application.GetType(coordinator)));

        var violations = coordinators.Except(declared, StringComparer.Ordinal).ToArray();

        Assert.True(violations.Length == 0,
            "Run a single unit of work, or declare the step coordinator in its module (ADR 0001): " + string.Join(", ", violations));
    }

    [Fact]
    public void A_step_coordinator_neither_receives_nor_runs_a_unit_of_work()
    {
        // El que ordena no guarda (ADR 0001, enmienda del 2026-12-06): sin límite propio, lo que llama entre un paso y otro (Jira, la
        // IA, Meta) nunca queda dentro de una transacción, y un paso nunca se anida en otro.
        List<string> declared = [];
        AddModuleStepCoordinators(declared);

        // Caso de control, al pie de este archivo: ControlSteps recibe y corre la unidad de trabajo, y Coordinator, no. Si el detector
        // no viera a quien guarda, la regla pasaría en silencio, también sin módulos que declaren coordinadores.
        var tests = typeof(TransactionBoundaryTests).Assembly;
        var controlSavers = Savers([tests]);
        Assert.Contains(typeof(ControlSteps).FullName!, controlSavers);
        Assert.DoesNotContain(typeof(Coordinator).FullName!, controlSavers);

        Assert.Empty(declared.Intersect(Savers(Scanned), StringComparer.Ordinal));
    }

    [Fact]
    public void Only_the_registration_names_the_concrete_unit_of_work()
    {
        // Las dos reglas anteriores miran el contrato. Quien construya, resuelva o llame a la clase concreta se las
        // saltearía, así que nadie más la nombra en su IL: ni como el tipo que declara lo que se llama, ni como argumento
        // genérico (GetRequiredService<UnitOfWork>()), ni en un typeof o un cast. Solo la registración en DI y la propia
        // clase.
        var owners = TypeUses
            .Where(use => use.Type == UnitOfWorkImplementation)
            .Select(use => use.Owner)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        // Casos de control: la clase se nombra a sí misma cuando llama a sus miembros (el tipo que declara el método), y
        // la registración la nombra solo como argumento genérico de AddScoped. Si el detector dejara de ver cualquiera de
        // las dos formas, falla acá en lugar de pasar en silencio.
        Assert.Contains(UnitOfWorkImplementation, owners);
        Assert.Contains(UnitOfWorkRegistration, owners);

        var violations = owners.Where(owner => owner != UnitOfWorkImplementation && owner != UnitOfWorkRegistration);

        Assert.Empty(violations);
    }

    [Fact]
    public void Only_the_unit_of_work_opens_commits_or_rolls_back_transactions()
    {
        var owners = Calls
            .Where(call => TransactionApiTypes.Contains(call.DeclaringType, StringComparer.Ordinal)
                && TransactionApiMethods.Contains(call.Method, StringComparer.Ordinal))
            .Select(call => call.Owner)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        Assert.Contains(UnitOfWorkImplementation, owners);

        var violations = owners.Where(owner => owner != UnitOfWorkImplementation);

        Assert.Empty(violations);
    }

    [Fact]
    public void Only_the_unit_of_work_saves_the_context()
    {
        // Cecil resuelve cada llamada a SaveChanges o SaveChangesAsync al método que de verdad se llama y mira si lo declara
        // DbContext, un tipo que hereda de él o una interfaz: el nombre del contexto no cuenta. Los autoguardados de
        // Identity, OpenIddict y Data Protection y el Migrator viven en otros ensamblados. El seed tampoco guarda por su
        // cuenta: corre en el límite de DatabaseSeeder, y lo suyo baja con esos autoguardados o con el guardado final.
        var owners = SaveOwners(Scanned);

        Assert.Contains(UnitOfWorkImplementation, owners);

        // Casos de control, al pie de este archivo y cada uno con su propio dueño (el detector agrupa por el tipo de nivel
        // superior, así que dos controles anidados en un mismo tipo se taparían entre sí). Ledger no se llama "DbContext"
        // y esconde SaveChanges: un filtro por el nombre del tipo no lo vería. Bookkeeper guarda por una interfaz que
        // Journal implementa con el SaveChangesAsync heredado: si las interfaces no contaran, tampoco.
        var controlOwners = SaveOwners([typeof(TransactionBoundaryTests).Assembly]);
        Assert.Contains(typeof(Ledger).FullName, controlOwners);
        Assert.Contains(typeof(Bookkeeper).FullName, controlOwners);

        var violations = owners.Where(owner => owner != UnitOfWorkImplementation);

        Assert.Empty(violations);
    }

    [Fact]
    public void Advisory_lock_sql_and_keys_live_in_one_place()
    {
        // El texto de la clave ES el lock: un prefijo escrito dos veces se puede desalinear y dejar de poner en fila. Las
        // claves del núcleo viven en AdvisoryLockKeys; un módulo suma sus prefijos y el tipo que guarda sus claves, y cada
        // prefijo vive solo en su dueño.
        List<string> modulePrefixes = [];
        AddModuleLockKeyPrefixes(modulePrefixes);
        List<string> moduleOwners = [];
        AddModuleLockKeyOwners(moduleOwners);

        var sqlOwners = Literals
            .Where(literal => literal.Value.Contains("pg_advisory", StringComparison.Ordinal)
                || literal.Value.Contains("pg_try_advisory", StringComparison.Ordinal))
            .Select(literal => literal.Owner)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var keyOwners = Literals
            .Where(literal => LockKeyPrefixes.Concat(modulePrefixes)
                .Any(prefix => literal.Value.StartsWith(prefix, StringComparison.Ordinal)))
            .Select(literal => literal.Owner)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        // Los dueños permitidos tienen que aparecer: si el detector dejara de verlos, la regla pasaría en silencio.
        Assert.Contains(AdvisoryLockExtensions, sqlOwners);
        Assert.Contains(AdvisoryLockKeys, keyOwners);
        Assert.All(moduleOwners, owner => Assert.Contains(owner, keyOwners));

        var violations = sqlOwners.Where(owner => owner != AdvisoryLockExtensions)
            .Concat(LockKeyViolations(Literals, modulePrefixes, moduleOwners));

        Assert.Empty(violations);
    }

    [Fact]
    public void Each_lock_key_prefix_lives_only_in_its_owner()
    {
        // Casos de control con literales armados a mano y un módulo inventado: un prefijo del núcleo fuera de
        // AdvisoryLockKeys, aunque sea en el dueño de las claves del módulo, falla; uno del módulo en AdvisoryLockKeys,
        // también.
        const string ControlKeys = "ArquitecturaBase.Infrastructure.Modules.Control.Persistence.ControlLockKeys";
        string[] modulePrefixes = ["control:"];
        string[] moduleOwners = [ControlKeys];

        Assert.Empty(LockKeyViolations(
            [new CallSites.Literal(AdvisoryLockKeys, "users:admins"), new CallSites.Literal(ControlKeys, "control:x")],
            modulePrefixes,
            moduleOwners));
        Assert.NotEmpty(LockKeyViolations([new CallSites.Literal(ControlKeys, "users:admins")], modulePrefixes, moduleOwners));
        Assert.NotEmpty(LockKeyViolations([new CallSites.Literal(AdvisoryLockKeys, "control:x")], modulePrefixes, moduleOwners));
        Assert.NotEmpty(LockKeyViolations(
            [new CallSites.Literal("ArquitecturaBase.Infrastructure.Persistence.Repositories.UserRepository", "control:x")],
            modulePrefixes,
            moduleOwners));
    }

    [Fact]
    public void Bulk_updates_and_deletes_only_where_documented()
    {
        // ExecuteUpdate y ExecuteDelete saltean los interceptores de auditoría y de borrado lógico: en el núcleo sólo se
        // permiten para filas técnicas sin IAuditable ni ISoftDeletable cuyo contenido cifrado no debe hidratarse en memoria
        // (EC-1: QueuedDelivery en DeliveryRepository.DeleteExpiredAsync); un módulo suma sus excepciones, cada una con su motivo.
        List<string> allowed =
        [
            "ArquitecturaBase.Infrastructure.Persistence.Repositories.DeliveryRepository",
        ];
        AddModuleBulkUpdateOwners(allowed);

        var owners = BulkUpdaters(Calls);

        // Caso de control, al pie de este archivo: Purger llama a ExecuteDeleteAsync. Así la regla prueba su detector
        // aunque el núcleo no tenga ninguna excepción.
        Assert.Contains(typeof(Purger).FullName, BulkUpdaters(CallSites.Calls(typeof(TransactionBoundaryTests).Assembly)));

        // Cada excepción tiene que aparecer: si quedara vieja, la regla la seguiría permitiendo en silencio.
        Assert.All(allowed, owner => Assert.Contains(owner, owners));

        var violations = owners.Where(owner => !allowed.Contains(owner, StringComparer.Ordinal));

        Assert.Empty(violations);
    }

    [Fact]
    public void Raw_sql_only_reads_locks_or_notifies()
    {
        // ADR 0039: el trabajo se escribe por EF, dentro de la unidad de trabajo que también guarda su mensaje. Un INSERT, un
        // UPDATE o un DELETE en SQL crudo saltearía la auditoría y el outbox: el SQL de la app sólo lee, toma locks o avisa. Se mira todo
        // texto de Application, Infrastructure y Api, salvo las migraciones: también el que arma un ayudante o corre por
        // ADO.NET. Las limpiezas que vacían contenido usan ExecuteUpdate, con su excepción en la regla anterior.
        var controls = CallSites.Literals(typeof(TransactionBoundaryTests).Assembly)
            .Where(literal => literal.Owner == typeof(RawWriter).FullName || literal.Owner == typeof(Locker).FullName);

        // Casos de control, al pie de este archivo: RawWriter devuelve trabajo a la cola con un UPDATE, y Locker toma un lock
        // con SELECT … FOR UPDATE, que no escribe. Las formas con alias o con ONLY también escriben.
        Assert.Equal([typeof(RawWriter).FullName!], SqlWriters(controls));
        Assert.All<string>(
            ["UPDATE ONLY \"Jobs\" AS j SET \"State\" = 1", "update jobs j set state = 1", "INSERT INTO jobs VALUES (1)",
                "DELETE FROM jobs", "TRUNCATE jobs", "MERGE INTO jobs USING other ON true"],
            sql => Assert.Matches(SqlWrite(), sql));
        Assert.All<string>(
            ["SELECT 1 FROM jobs FOR UPDATE", "SELECT * FROM jobs FOR NO KEY UPDATE SKIP LOCKED", "SELECT 1 FROM jobs FOR UPDATE OF jobs NOWAIT"],
            sql => Assert.DoesNotMatch(SqlWrite(), sql));

        // Si no viera el SQL de la app, la regla pasaría en silencio: el núcleo toma sus locks con SQL crudo.
        Assert.Contains(Literals, literal => literal.Value.Contains("FOR UPDATE", StringComparison.Ordinal));

        Assert.Empty(SqlWriters(Literals));
    }

    [Fact]
    public void The_unit_of_work_has_a_single_way_to_save()
    {
        // Si alguien vuelve a agregar SaveChangesAsync (o cualquier otra forma de guardar), falla acá.
        var method = Assert.Single(typeof(IUnitOfWork).GetMethods());
        Assert.Equal(nameof(IUnitOfWork.ExecuteInTransactionAsync), method.Name);
        Assert.True(method.IsGenericMethodDefinition);

        var result = Assert.Single(method.GetGenericArguments());
        Assert.Equal(
            [
                typeof(Func<,>).MakeGenericType(typeof(CancellationToken), typeof(Task<>).MakeGenericType(result)),
                typeof(CommitPolicy),
                typeof(CancellationToken),
            ],
            method.GetParameters().Select(parameter => parameter.ParameterType));
        Assert.Equal(["OnSuccess", "OnAnyResult"], Enum.GetNames<CommitPolicy>());
    }

    /// <summary>Los tipos de un módulo que pueden tener literales con un prefijo de lock: los que guardan sus claves.</summary>
    private static void AddModuleLockKeyOwners(List<string> owners) => owners.AddRange(Support.ModuleTestContributions.All.SelectMany(x => x.LockOwners));

    /// <summary>Los prefijos de las claves de lock de un módulo, como <see cref="LockKeyPrefixes"/>.</summary>
    private static void AddModuleLockKeyPrefixes(List<string> prefixes) => prefixes.AddRange(Support.ModuleTestContributions.All.SelectMany(x => x.LockPrefixes));

    /// <summary>Los tipos de un módulo que pueden llamar a ExecuteUpdate o ExecuteDelete, cada uno con su motivo.</summary>
    private static void AddModuleBulkUpdateOwners(List<string> owners) => owners.AddRange(Support.ModuleTestContributions.All.SelectMany(x => x.BulkUpdateOwners));

    /// <summary>Los coordinadores de pasos que declara un módulo (ADR 0001, enmienda del 2026-12-06), cada uno con su motivo.</summary>
    private static void AddModuleStepCoordinators(List<string> coordinators) =>
        coordinators.AddRange(Support.ModuleTestContributions.All.SelectMany(x => x.StepCoordinators));

    /// <summary>Quienes guardan en <paramref name="assemblies"/>: los que reciben la unidad de trabajo y los que corren su límite.</summary>
    private static string[] Savers(IReadOnlyCollection<Assembly> assemblies) =>
    [
        .. Receivers(assemblies.SelectMany(assembly => assembly.GetTypes()))
            .Select(type => type.FullName!)
            .Concat(assemblies
                .SelectMany(assembly => CallSites.Calls(assembly))
                .Where(call => call.DeclaringType == UnitOfWorkContract && call.Method == nameof(IUnitOfWork.ExecuteInTransactionAsync))
                .Select(call => call.Owner))
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>
    /// Los tipos de <paramref name="owners"/> que no reciben la unidad de trabajo y tienen un método público cuyo recorrido corre
    /// más de un límite ajeno (<see cref="UnitsOfWork"/>), buscados en <paramref name="assemblies"/>.
    /// </summary>
    private static string[] StepCoordinators(IReadOnlyCollection<Assembly> assemblies, Assembly owners)
    {
        var savers = Receivers(owners.GetTypes()).Select(type => type.FullName!).ToHashSet(StringComparer.Ordinal);

        return
        [
            .. UnitsOfWork(assemblies).Paths
                .Where(path => path.Count > 1 && owners.GetType(path.Owner) is not null && !savers.Contains(path.Owner))
                .Select(path => path.Owner)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// Los límites ajenos: los métodos de un contrato cuya implementación, en <paramref name="assemblies"/>, corre en su recorrido
    /// un ExecuteInTransactionAsync o, por otro contrato, uno de estos. Se buscan hasta que no aparece ninguno nuevo, y vuelven con
    /// los recorridos de la última vuelta, que cuentan los dos. Cada ensamblado se lee una vez. No sigue contratos genéricos ni
    /// implementaciones explícitas o anidadas, que no están en los recorridos públicos de un tipo de nivel superior: hoy no hay.
    /// </summary>
    private static (HashSet<(string Contract, string Method)> Units, CallSites.PathCalls[] Paths) UnitsOfWork(IReadOnlyCollection<Assembly> assemblies)
    {
        HashSet<(string Contract, string Method)> units = [];
        var calls = assemblies.SelectMany(CallSites.ProjectCallsOnPublicPaths).ToArray();
        var implementations = assemblies
            .SelectMany(assembly => assembly.GetTypes())
            .Where(type => type is { IsClass: true, IsAbstract: false, IsGenericTypeDefinition: false, FullName: not null })
            .SelectMany(type => type.GetInterfaces()
                .Where(contract => contract is { IsGenericType: false, FullName: not null })
                .Select(contract => type.GetInterfaceMap(contract))
                // Por el tipo que declara el método: una implementación heredada de una clase base está en el recorrido de la base.
                .SelectMany(map => map.InterfaceMethods.Zip(map.TargetMethods, (contract, target) =>
                    (Implementation: target.DeclaringType!.FullName!, target.Name, Unit: (map.InterfaceType.FullName!, contract.Name)))))
            .ToArray();

        while (true)
        {
            var paths = calls
                .Where(call => call.DeclaringType == UnitOfWorkContract && call.Called == nameof(IUnitOfWork.ExecuteInTransactionAsync)
                    || units.Contains((call.DeclaringType, call.Called)))
                .GroupBy(call => (call.Owner, call.Method, call.Signature))
                .Select(group => new CallSites.PathCalls(group.Key.Owner, group.Key.Method, group.Sum(call => call.Count)))
                .ToArray();
            var running = paths.Select(path => (path.Owner, path.Method)).ToHashSet();
            var found = implementations
                .Where(implementation => running.Contains((implementation.Implementation, implementation.Name)))
                .Select(implementation => implementation.Unit)
                .ToHashSet();

            if (found.IsSubsetOf(units))
            {
                return (units, paths);
            }

            units.UnionWith(found);
        }
    }

    /// <summary>
    /// Los literales con un prefijo de lock que no están en su dueño: los del núcleo (<see cref="LockKeyPrefixes"/>) van
    /// solo en AdvisoryLockKeys, y los de un módulo, solo en el tipo que guarda las claves del módulo.
    /// </summary>
    private static string[] LockKeyViolations(
        IEnumerable<CallSites.Literal> literals,
        IReadOnlyCollection<string> modulePrefixes,
        IReadOnlyCollection<string> moduleOwners) =>
    [
        .. literals
            .Where(literal => LockKeyPrefixes.Any(prefix => literal.Value.StartsWith(prefix, StringComparison.Ordinal))
                ? literal.Owner != AdvisoryLockKeys
                : modulePrefixes.Any(prefix => literal.Value.StartsWith(prefix, StringComparison.Ordinal))
                    && !moduleOwners.Contains(literal.Owner, StringComparer.Ordinal))
            .Select(literal => $"{literal.Owner}: {literal.Value}")
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>Quienes llaman a ExecuteInTransactionAsync por el contrato.</summary>
    private static string[] UnitOfWorkRunners() =>
    [
        .. Calls
            .Where(call => call.DeclaringType == UnitOfWorkContract
                && call.Method == nameof(IUnitOfWork.ExecuteInTransactionAsync))
            .Select(call => call.Owner)
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>Cuántos ExecuteInTransactionAsync hay en el recorrido de cada método público que llega a alguno.</summary>
    private static CallSites.PathCalls[] BoundaryPaths(IEnumerable<Assembly> assemblies) =>
    [
        .. assemblies.SelectMany(assembly =>
            CallSites.CallsOnPublicPaths(assembly, UnitOfWorkContract, nameof(IUnitOfWork.ExecuteInTransactionAsync))),
    ];

    /// <summary>Los tipos con un texto que escribe en SQL, fuera de las migraciones, que cambian el esquema.</summary>
    private static string[] SqlWriters(IEnumerable<CallSites.Literal> literals) =>
    [
        .. literals
            .Where(literal => !literal.Owner.Contains(".Migrations.", StringComparison.Ordinal) && SqlWrite().IsMatch(literal.Value))
            .Select(literal => literal.Owner)
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>
    /// Un INSERT, un DELETE, un MERGE, un TRUNCATE o un UPDATE con su SET, también con ONLY o con un alias. «FOR UPDATE» es un
    /// lock y no entra.
    /// </summary>
    [GeneratedRegex(@"\b(INSERT\s+INTO|DELETE\s+FROM|MERGE\s+INTO|TRUNCATE)\b|\bUPDATE\s+(ONLY\s+)?\S+(\s+(AS\s+)?\w+)?\s+SET\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SqlWrite();

    /// <summary>Quienes llaman a ExecuteUpdate o a ExecuteDelete, que saltean los interceptores.</summary>
    private static string[] BulkUpdaters(IEnumerable<CallSites.Call> calls) =>
    [
        .. calls
            .Where(call => BulkMethods.Contains(call.Method, StringComparer.Ordinal))
            .Select(call => call.Owner)
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>Los tipos que reciben por constructor el contrato o la clase concreta de la unidad de trabajo.</summary>
    private static Type[] Receivers(IEnumerable<Type> types) =>
    [
        .. types
            .Where(type => !type.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false))
            .Where(type => type
                .GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Any(constructor => constructor.GetParameters().Any(parameter =>
                    parameter.ParameterType == typeof(IUnitOfWork) || parameter.ParameterType == UnitOfWorkClass))),
    ];

    /// <summary>
    /// Quienes llaman a SaveChanges o SaveChangesAsync de un contexto o de una interfaz, por el tipo que de verdad declara
    /// el método y no por el nombre que figura en la llamada.
    /// </summary>
    private static string[] SaveOwners(IEnumerable<Assembly> assemblies) =>
    [
        .. assemblies
            .SelectMany(assembly => CallSites.CallsThatCanReach(assembly, typeof(DbContext), SaveMethods))
            .Select(call => call.Owner)
            .Distinct(StringComparer.Ordinal),
    ];

    /// <summary>
    /// Un tipo armado en memoria cuyo constructor recibe <paramref name="dependency"/>. No se instancia nunca: alcanza con
    /// que la reflexión vea el parámetro, aunque su tipo sea interno de otro ensamblado.
    /// </summary>
    private static Type TypeReceiving(Type dependency)
    {
        var name = new AssemblyName("TransactionBoundaryControl");
        var type = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.RunAndCollect)
            .DefineDynamicModule(name.Name!)
            .DefineType("TransactionBoundaryControl.Receiver", TypeAttributes.Public | TypeAttributes.Sealed);
        var il = type.DefineConstructor(MethodAttributes.Public, CallingConventions.Standard, [dependency]).GetILGenerator();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Call, typeof(object).GetConstructor(Type.EmptyTypes)!);
        il.Emit(OpCodes.Ret);

        return type.CreateType();
    }
}

// Los casos de control de Only_the_unit_of_work_saves_the_context, de Bulk_updates_and_deletes_only_where_documented y de
// Each_public_method_of_an_entry_point_runs_one_unit_of_work_at_most. Van fuera de TransactionBoundaryTests y cada uno es
// su propio dueño. No se ejecutan nunca: solo importa su IL.

/// <summary>
/// Un contexto que no se llama "DbContext" y esconde SaveChanges con <c>new</c>, así quien lo llama referencia
/// Ledger::SaveChanges y no la declaración de DbContext.
/// </summary>
file sealed class Ledger : DbContext
{
    public new int SaveChanges() => throw new NotSupportedException();

    public static int SaveOnce()
    {
        using var ledger = new Ledger();

        return ledger.SaveChanges();
    }
}

/// <summary>
/// La forma de sacar el guardado de EF más común en una plantilla por capas: una interfaz sin referencias a EF que el
/// contexto implementa con el método que hereda de DbContext.
/// </summary>
file interface IJournal
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}

/// <summary>Implementa IJournal sin escribir nada: el SaveChangesAsync heredado de DbContext alcanza.</summary>
file abstract class Journal : DbContext, IJournal;

/// <summary>
/// Guarda por IJournal: el IL referencia IJournal::SaveChangesAsync, un método que declara la interfaz, no DbContext.
/// </summary>
file static class Bookkeeper
{
    public static Task<int> Save(IJournal journal) => journal.SaveChangesAsync();
}

/// <summary>Borra en bloque con ExecuteDeleteAsync, que saltea los interceptores de auditoría y de borrado lógico.</summary>
file static class Purger
{
    public static Task<int> Purge(IQueryable<Ledger> rows, CancellationToken cancellationToken) =>
        rows.ExecuteDeleteAsync(cancellationToken);
}

/// <summary>Devuelve trabajo a la cola con un UPDATE en SQL crudo, por fuera de la unidad de trabajo (ADR 0039).</summary>
file static class RawWriter
{
    public static Task<int> Requeue(DbContext db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync("UPDATE \"Jobs\" SET \"State\" = 'Pending' WHERE \"State\" = 'Failed'", cancellationToken);
}

/// <summary>Toma un lock con SQL crudo: lee y no escribe.</summary>
file static class Locker
{
    public static Task<int> Lock(DbContext db, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlRawAsync("SELECT 1 FROM \"Jobs\" WHERE \"Id\" = 1 FOR NO KEY UPDATE SKIP LOCKED", cancellationToken);
}

/// <summary>
/// Un punto de entrada con los tres caminos que el recorrido tiene que seguir. OnceAsync abre su único límite dentro de una
/// lambda async, como las que recibe OperationLog.RunAsync: el método público no lo tiene en su propio IL. TwiceAsync
/// llama dos veces a un privado que abre uno, desde su máquina de estado. NestedAsync abre uno dentro del trabajo de otro.
/// </summary>
file sealed class Boundaries(IUnitOfWork unitOfWork)
{
    public Task<Result> OnceAsync(CancellationToken cancellationToken) =>
        Logged(async () => await unitOfWork.ExecuteInTransactionAsync(SaveCoreAsync, CommitPolicy.OnSuccess, cancellationToken));

    public async Task<Result> TwiceAsync(CancellationToken cancellationToken)
    {
        await SaveAsync(cancellationToken);

        return await SaveAsync(cancellationToken);
    }

    public Task<Result> NestedAsync(CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(SaveAsync, CommitPolicy.OnSuccess, cancellationToken);

    private Task<Result> SaveAsync(CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(SaveCoreAsync, CommitPolicy.OnSuccess, cancellationToken);

    private static Task<Result> SaveCoreAsync(CancellationToken cancellationToken) => Task.FromResult(Result.Success());

    private static Task<Result> Logged(Func<Task<Result>> work) => work();
}

/// <summary>Los pasos de un coordinador de control: cada método abre su único límite, como los <c>*Steps</c> de Soporte.</summary>
file interface IControlSteps
{
    Task<Result> ReserveAsync(CancellationToken cancellationToken);

    Task<Result> CompleteAsync(CancellationToken cancellationToken);
}

file sealed class ControlSteps(IUnitOfWork unitOfWork) : IControlSteps
{
    public Task<Result> ReserveAsync(CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(SaveCoreAsync, CommitPolicy.OnSuccess, cancellationToken);

    public Task<Result> CompleteAsync(CancellationToken cancellationToken) =>
        unitOfWork.ExecuteInTransactionAsync(SaveCoreAsync, CommitPolicy.OnSuccess, cancellationToken);

    private static Task<Result> SaveCoreAsync(CancellationToken cancellationToken) => Task.FromResult(Result.Success());
}

/// <summary>Corre en orden los dos pasos sin límite propio, con lo de afuera entre uno y otro: un coordinador de pasos.</summary>
file sealed class Coordinator(IControlSteps steps)
{
    public async Task<Result> RunAsync(CancellationToken cancellationToken)
    {
        var reserved = await steps.ReserveAsync(cancellationToken);

        return reserved.IsFailure ? reserved : await steps.CompleteAsync(cancellationToken);
    }
}

/// <summary>Corre un solo paso: delega, como un controller, y no es un coordinador.</summary>
file sealed class OneStep(IControlSteps steps)
{
    public Task<Result> RunAsync(CancellationToken cancellationToken) => steps.ReserveAsync(cancellationToken);
}
