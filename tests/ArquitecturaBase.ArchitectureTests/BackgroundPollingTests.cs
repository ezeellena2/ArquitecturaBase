using System.Reflection;
using ArquitecturaBase.ArchitectureTests.BackgroundPolling.ApplicationControls;
using ArquitecturaBase.ArchitectureTests.BackgroundPolling.HostedControls;
using ArquitecturaBase.ArchitectureTests.BackgroundPolling.TechnicalControls;
using ArquitecturaBase.ArchitectureTests.Support;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// ADR 0039 (MW7, AB-300): ningún <see cref="BackgroundService"/> o <see cref="IHostedService"/> propio busca trabajo con esperas
/// fijas o temporizadores (<see cref="Task.Delay(TimeSpan, CancellationToken)"/>, <see cref="PeriodicTimer"/>,
/// <see cref="TimeProvider.CreateTimer"/>, <see cref="Timer"/>, <see cref="System.Timers.Timer"/>, <see cref="Thread.Sleep(int)"/>
/// o <see cref="WaitHandle.WaitOne(int)"/>). Lo que despierta al guardar va con RabbitMQ y los procesos por reloj van con Hangfire.
/// Sólo quedan los barridos únicos de arranque (<c>*Startup</c> o <see cref="IModuleArchitectureContribution.OneShotStartupHostedServices"/>)
/// y los lectores explícitos de un <c>Channel</c> en memoria con nombre y motivo. En Application, <c>Task.Delay</c> sólo se admite
/// en los <c>*RoundService</c> cuyo contrato inyecta un <c>*Handler</c> de RabbitMQ y en las esperas declaradas dentro de un pedido
/// HTTP activo (<see cref="IModuleArchitectureContribution.RequestBoundWaitServices"/>, H14). En Infrastructure y Api, los tipos
/// no-<see cref="IHostedService"/> tampoco pueden usar primitivas de espera o temporizadores fuera de los componentes técnicos
/// acotados declarados con motivo.
/// </summary>
public sealed class BackgroundPollingTests
{
    private const string TaskType = "System.Threading.Tasks.Task";
    private const string DelayMethod = "Delay";
    private const string TimeProviderType = "System.TimeProvider";
    private const string CreateTimerMethod = "CreateTimer";
    private const string ThreadType = "System.Threading.Thread";
    private const string SleepMethod = "Sleep";
    private const string WaitHandleType = "System.Threading.WaitHandle";
    private const string WaitOneMethod = "WaitOne";

    private static readonly HashSet<string> ForbiddenTimerTypes = new(StringComparer.Ordinal)
    {
        "System.Threading.PeriodicTimer",
        "System.Threading.Timer",
        "System.Timers.Timer",
    };

    private static readonly Dictionary<string, string> CoreBoundedTechnicalWaitTypes = new(StringComparer.Ordinal)
    {
        ["ArquitecturaBase.Infrastructure.Caching.RedisCache"] =
            "Reintento corto acotado dentro de una operación activa de caché en Redis, nunca en reposo.",
        ["ArquitecturaBase.Infrastructure.Jobs.HangfireRecurringJobRegistrar"] =
            "Reintentos de la sincronización de recurrentes al arrancar, sólo tras una falla transitoria y hasta completarla (M2); nunca en reposo.",
        ["ArquitecturaBase.Infrastructure.Messaging.DispatchReconnect"] =
            "Espera exponencial sólo después de perder el canal de RabbitMQ o la sesión de PostgreSQL (ADR 0050).",
        ["ArquitecturaBase.Infrastructure.LiveNotices.LiveNoticeHub"] =
            "Keepalive SSE atado a una conexión HTTP abierta (ADR 0043); sin clientes conectados no corre nada.",
    };

    private static readonly Assembly ApplicationAssembly = Assembly.Load("ArquitecturaBase.Application");
    private static readonly Assembly InfrastructureAssembly = Assembly.Load("ArquitecturaBase.Infrastructure");
    private static readonly Assembly ApiAssembly = Assembly.Load("ArquitecturaBase.Api");

    [Fact]
    public void Infrastructure_waits_for_application_start_through_one_shared_helper()
    {
        var owners = CallSites.Calls(InfrastructureAssembly)
            .Where(call => call.DeclaringType == typeof(IHostApplicationLifetime).FullName && call.Method == "get_ApplicationStarted")
            .Select(call => call.Owner)
            .Distinct(StringComparer.Ordinal);

        Assert.Equal("ArquitecturaBase.Infrastructure.Messaging.HostStartup", Assert.Single(owners));
    }

    private static readonly Assembly[] Production =
    [
        ApplicationAssembly,
        InfrastructureAssembly,
        ApiAssembly,
    ];

    [Fact]
    public void Hosted_services_never_poll_with_fixed_delays_or_periodic_timers()
    {
        var declaredChannelWorkers = DeclaredInMemoryChannelWorkers();
        foreach (var (worker, reason) in declaredChannelWorkers)
        {
            Assert.False(string.IsNullOrWhiteSpace(reason), $"{worker} must explain why it stays as an in-memory channel worker.");
            Assert.NotNull(InfrastructureAssembly.GetType(worker));
        }

        var declaredOneShotHosted = DeclaredOneShotStartupHostedServices();
        foreach (var (hosted, reason) in declaredOneShotHosted)
        {
            Assert.False(string.IsNullOrWhiteSpace(reason), $"{hosted} must explain why it runs as a one-shot startup hosted service.");
            Assert.NotNull(InfrastructureAssembly.GetType(hosted) ?? ApiAssembly.GetType(hosted));
        }

        var controlChannelWorkers = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [typeof(ControlDeclaredChannelBackgroundService).FullName!] = "Control in-memory channel reader.",
        };
        var controlOneShotHosted = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [typeof(ControlDeclaredOneShotHostedService).FullName!] = "Control one-shot startup hosted service.",
        };
        var controlViolations = HostedServiceViolations(
            [typeof(BackgroundPollingTests).Assembly],
            "ArquitecturaBase.ArchitectureTests.BackgroundPolling.HostedControls.",
            controlChannelWorkers,
            controlOneShotHosted);

        Assert.Equal(
            [
                typeof(ControlDelayPollingBackgroundService).FullName!,
                typeof(ControlTimerDirectHostedService).FullName!,
                typeof(ControlTimerPollingBackgroundService).FullName!,
                typeof(ControlUndeclaredBackgroundService).FullName!,
                typeof(ControlUndeclaredDirectHostedService).FullName!,
            ],
            controlViolations.Select(violation => violation.Owner).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

        var productionHosted = Production.SelectMany(assembly => HostedServices(assembly, "ArquitecturaBase.")).ToList();
        Assert.NotEmpty(productionHosted);

        var violations = HostedServiceViolations(Production, "ArquitecturaBase.", declaredChannelWorkers, declaredOneShotHosted);
        Assert.True(
            violations.Count == 0,
            "Hosted services polling or undeclared:" + Environment.NewLine
            + string.Join(Environment.NewLine, violations.Select(item => $"{item.Owner}: {item.Reason}")));
    }

    [Fact]
    public void Application_services_only_wait_in_message_rounds_or_declared_request_waits()
    {
        var declaredRequestWaits = DeclaredRequestBoundWaits();
        foreach (var (service, reason) in declaredRequestWaits)
        {
            Assert.False(string.IsNullOrWhiteSpace(reason), $"{service} must explain why it waits inside an active request.");
            Assert.NotNull(ApplicationAssembly.GetType(service));
        }

        var controlAllowed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [typeof(ControlDeclaredRequestWaitService).FullName!] = "Control request-bound wait.",
        };
        var controlViolations = ApplicationWaitViolations(
            typeof(BackgroundPollingTests).Assembly,
            typeof(BackgroundPollingTests).Assembly,
            "ArquitecturaBase.ArchitectureTests.BackgroundPolling.ApplicationControls.",
            controlAllowed,
            handlerNamespaceSuffix: ".HandlerControls");
        Assert.Equal(
            [
                typeof(ControlPollingApplicationService).FullName!,
                typeof(ControlSleepApplicationService).FullName!,
                typeof(ControlTimeProviderTimerApplicationService).FullName!,
                typeof(ControlUnboundRoundService).FullName!,
            ],
            controlViolations);

        var violations = ApplicationWaitViolations(
            ApplicationAssembly,
            InfrastructureAssembly,
            "ArquitecturaBase.Application.",
            declaredRequestWaits);
        Assert.Empty(violations);
    }

    [Fact]
    public void Technical_types_only_use_wait_primitives_in_declared_bounded_components()
    {
        var declaredTechnicalWaits = DeclaredBoundedTechnicalWaitTypes();
        foreach (var (owner, reason) in declaredTechnicalWaits)
        {
            Assert.False(string.IsNullOrWhiteSpace(reason), $"{owner} must explain why its technical wait is bounded and never polls idle.");
            Assert.NotNull(InfrastructureAssembly.GetType(owner) ?? ApiAssembly.GetType(owner));
        }

        var controlAllowed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [typeof(ControlDeclaredTechnicalWait).FullName!] = "Control bounded technical retry.",
        };
        var controlViolations = TechnicalWaitViolations(
            [typeof(BackgroundPollingTests).Assembly],
            "ArquitecturaBase.ArchitectureTests.BackgroundPolling.TechnicalControls.",
            controlAllowed,
            out var unusedControlDeclarations);
        Assert.Empty(unusedControlDeclarations);
        Assert.Equal(
            [
                typeof(ControlHelperProcessor).FullName!,
                typeof(ControlSleepProcessor).FullName!,
                typeof(ControlThreadingTimerProcessor).FullName!,
                typeof(ControlTimeProviderTimerProcessor).FullName!,
                typeof(ControlTimersTimerProcessor).FullName!,
                typeof(ControlWaitHandleProcessor).FullName!,
            ],
            controlViolations);

        var violations = TechnicalWaitViolations(
            [InfrastructureAssembly, ApiAssembly],
            "ArquitecturaBase.",
            declaredTechnicalWaits,
            out var unusedDeclarations);
        Assert.Empty(unusedDeclarations);
        Assert.Empty(violations);
    }

    private static List<(string Owner, string Reason)> HostedServiceViolations(
        IEnumerable<Assembly> assemblies,
        string namespacePrefix,
        Dictionary<string, string> allowedChannelWorkers,
        Dictionary<string, string> allowedOneShotHostedServices)
    {
        var violations = new List<(string Owner, string Reason)>();

        foreach (var assembly in assemblies)
        {
            var hostedTypes = HostedServices(assembly, namespacePrefix).ToDictionary(type => type.FullName!, StringComparer.Ordinal);
            if (hostedTypes.Count == 0)
            {
                continue;
            }

            var calls = CallSites.Calls(assembly);
            var waitUsages = FindWaitUsages(assembly, namespacePrefix);

            foreach (var (fullName, type) in hostedTypes)
            {
                foreach (var reason in waitUsages.Where(item => item.Owner == fullName).Select(item => item.Reason))
                {
                    violations.Add((fullName, reason));
                }

                var readsChannel = calls.Any(call => call.Owner == fullName && call.Method is "WaitToReadAsync" or "ReadAllAsync");
                var isOneShotStartup = type.Name.EndsWith("Startup", StringComparison.Ordinal) && !readsChannel;

                if (typeof(BackgroundService).IsAssignableFrom(type))
                {
                    var isDeclaredChannelReader = allowedChannelWorkers.ContainsKey(fullName) && readsChannel;

                    var isDispatchListener = fullName == "ArquitecturaBase.Infrastructure.Messaging.RabbitDispatch"
                        && calls.Any(call => call.Owner == fullName && call.DeclaringType == "Npgsql.NpgsqlConnection"
                            && call.Method == "WaitAsync")
                        && calls.Any(call => call.Owner == fullName && call.Method == "BasicConsumeAsync");
                    if (!isOneShotStartup && !isDeclaredChannelReader && !isDispatchListener)
                    {
                        violations.Add((fullName, "is a long-lived BackgroundService outside *Startup and InMemoryChannelWorkers"));
                    }
                }
                else
                {
                    var isDeclaredOneShot = allowedOneShotHostedServices.ContainsKey(fullName) && !readsChannel;
                    var isCalendarListener = fullName == "ArquitecturaBase.Infrastructure.Jobs.PassiveHangfireServer"
                        && calls.Any(call => call.Owner == fullName && call.DeclaringType == "Npgsql.NpgsqlConnection"
                            && call.Method == "WaitAsync")
                        && calls.Any(call => call.Owner == fullName && call.DeclaringType == "Hangfire.Server.Worker"
                            && call.Method == "Execute");
                    if (!isOneShotStartup && !isDeclaredOneShot && !isCalendarListener)
                    {
                        violations.Add((fullName, "implements IHostedService directly outside *Startup and OneShotStartupHostedServices"));
                    }
                }
            }
        }

        return violations;
    }

    private static string[] ApplicationWaitViolations(
        Assembly applicationAssembly,
        Assembly handlerAssembly,
        string namespacePrefix,
        Dictionary<string, string> allowedRequestWaits,
        string handlerNamespaceSuffix = ".Messaging")
    {
        var boundRounds = BoundRoundServices(applicationAssembly, handlerAssembly, handlerNamespaceSuffix);
        var waitUsages = FindWaitUsages(applicationAssembly, namespacePrefix);

        return
        [
            .. waitUsages
                .Where(usage => !(usage.IsTaskDelay && (boundRounds.Contains(usage.Owner) || allowedRequestWaits.ContainsKey(usage.Owner))))
                .Select(usage => usage.Owner)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    private static string[] TechnicalWaitViolations(
        IEnumerable<Assembly> assemblies,
        string namespacePrefix,
        Dictionary<string, string> allowedTechnicalWaits,
        out string[] unusedDeclarations)
    {
        var observedAllowed = new HashSet<string>(StringComparer.Ordinal);
        var violations = new HashSet<string>(StringComparer.Ordinal);

        foreach (var assembly in assemblies)
        {
            var hostedNames = HostedServices(assembly, namespacePrefix)
                .Select(type => type.FullName!)
                .ToHashSet(StringComparer.Ordinal);

            foreach (var usage in FindWaitUsages(assembly, namespacePrefix))
            {
                if (hostedNames.Contains(usage.Owner))
                {
                    continue;
                }

                if (allowedTechnicalWaits.ContainsKey(usage.Owner))
                {
                    observedAllowed.Add(usage.Owner);
                }
                else
                {
                    violations.Add(usage.Owner);
                }
            }
        }

        unusedDeclarations =
        [
            .. allowedTechnicalWaits.Keys
                .Where(owner => !observedAllowed.Contains(owner))
                .Order(StringComparer.Ordinal),
        ];

        return [.. violations.Order(StringComparer.Ordinal)];
    }

    private static List<(string Owner, string Reason, bool IsTaskDelay)> FindWaitUsages(Assembly assembly, string namespacePrefix)
    {
        var usages = new List<(string Owner, string Reason, bool IsTaskDelay)>();

        foreach (var call in CallSites.Calls(assembly))
        {
            if (!call.Owner.StartsWith(namespacePrefix, StringComparison.Ordinal))
            {
                continue;
            }

            if (call.DeclaringType == TaskType && call.Method == DelayMethod)
            {
                usages.Add((call.Owner, "calls Task.Delay", true));
            }
            else if (call.DeclaringType == TimeProviderType && call.Method == CreateTimerMethod)
            {
                usages.Add((call.Owner, "calls TimeProvider.CreateTimer", false));
            }
            else if (call.DeclaringType == ThreadType && call.Method == SleepMethod)
            {
                usages.Add((call.Owner, "calls Thread.Sleep", false));
            }
            else if (call.DeclaringType == WaitHandleType && call.Method == WaitOneMethod)
            {
                usages.Add((call.Owner, "calls WaitHandle.WaitOne", false));
            }
        }

        foreach (var use in CallSites.TypeUses(assembly))
        {
            if (use.Owner.StartsWith(namespacePrefix, StringComparison.Ordinal) && ForbiddenTimerTypes.Contains(use.Type))
            {
                usages.Add((use.Owner, $"uses {use.Type}", false));
            }
        }

        return usages;
    }

    private static HashSet<string> BoundRoundServices(Assembly applicationAssembly, Assembly handlerAssembly, string handlerNamespaceSuffix)
    {
        var handlerContracts = handlerAssembly.GetTypes()
            .Where(type => type.IsClass
                && type.Name.EndsWith("Handler", StringComparison.Ordinal)
                && (type.Namespace?.EndsWith(handlerNamespaceSuffix, StringComparison.Ordinal) ?? false))
            .SelectMany(handler => handler.GetConstructors().SelectMany(constructor => constructor.GetParameters()))
            .Select(parameter => parameter.ParameterType)
            .Where(contract => contract.IsInterface && contract.Name.EndsWith("RoundService", StringComparison.Ordinal))
            .ToHashSet();

        return applicationAssembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                && type.Name.EndsWith("RoundService", StringComparison.Ordinal)
                && type.GetInterfaces().Any(handlerContracts.Contains))
            .Select(type => type.FullName!)
            .ToHashSet(StringComparer.Ordinal);
    }

    private static IEnumerable<Type> HostedServices(Assembly assembly, string namespacePrefix) =>
        assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                && (type.FullName?.StartsWith(namespacePrefix, StringComparison.Ordinal) ?? false)
                && typeof(IHostedService).IsAssignableFrom(type));

    private static Dictionary<string, string> DeclaredInMemoryChannelWorkers() =>
        CollectModuleDeclarations(contribution => contribution.InMemoryChannelWorkers);

    private static Dictionary<string, string> DeclaredRequestBoundWaits() =>
        CollectModuleDeclarations(contribution => contribution.RequestBoundWaitServices);

    private static Dictionary<string, string> DeclaredOneShotStartupHostedServices() =>
        CollectModuleDeclarations(contribution => contribution.OneShotStartupHostedServices);

    private static Dictionary<string, string> DeclaredBoundedTechnicalWaitTypes()
    {
        var declared = CollectModuleDeclarations(contribution => contribution.BoundedTechnicalWaitTypes);
        foreach (var (owner, reason) in CoreBoundedTechnicalWaitTypes)
        {
            declared.Add(owner, reason);
        }

        return declared;
    }

    private static Dictionary<string, string> CollectModuleDeclarations(
        Func<IModuleArchitectureContribution, IReadOnlyDictionary<string, string>> selector)
    {
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var contribution in ModuleTestContributions.All)
        {
            foreach (var (owner, reason) in selector(contribution))
            {
                declared.Add(owner, reason);
            }
        }

        return declared;
    }
}
