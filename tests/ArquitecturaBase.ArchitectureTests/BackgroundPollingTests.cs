using System.Reflection;
using ArquitecturaBase.ArchitectureTests.BackgroundPolling.ApplicationControls;
using ArquitecturaBase.ArchitectureTests.BackgroundPolling.HostedControls;
using ArquitecturaBase.ArchitectureTests.Support;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// ADR 0039 (MW7, AB-300): ningún <see cref="BackgroundService"/> o <see cref="IHostedService"/> propio busca trabajo con un
/// bucle de <see cref="Task.Delay(TimeSpan, CancellationToken)"/> o <see cref="PeriodicTimer"/>. Lo que despierta al guardar va
/// con Wolverine y los procesos por reloj van con Hangfire. Sólo quedan los barridos únicos de arranque (<c>*Startup</c>) y los
/// lectores explícitos de un <c>Channel</c> en memoria con nombre y motivo. En Application, <c>Task.Delay</c> sólo se admite en
/// los <c>*RoundService</c> de Wolverine (esperas cortas acotadas en memoria) y en las esperas declaradas dentro de un pedido
/// HTTP activo (<see cref="IModuleArchitectureContribution.RequestBoundWaitServices"/>, H14).
/// </summary>
public sealed class BackgroundPollingTests
{
    private const string PeriodicTimerType = "System.Threading.PeriodicTimer";
    private const string TaskType = "System.Threading.Tasks.Task";
    private const string DelayMethod = "Delay";

    private static readonly Assembly ApplicationAssembly = Assembly.Load("ArquitecturaBase.Application");
    private static readonly Assembly InfrastructureAssembly = Assembly.Load("ArquitecturaBase.Infrastructure");
    private static readonly Assembly ApiAssembly = Assembly.Load("ArquitecturaBase.Api");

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

        // Casos de control: detecta Task.Delay, PeriodicTimer y un BackgroundService sin declarar; deja pasar un *Startup y un
        // lector de Channel explícito con motivo.
        var controlAllowed = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [typeof(ControlDeclaredChannelBackgroundService).FullName!] = "Control in-memory channel reader.",
        };
        var controlViolations = HostedServiceViolations(
            [typeof(BackgroundPollingTests).Assembly],
            "ArquitecturaBase.ArchitectureTests.BackgroundPolling.HostedControls.",
            controlAllowed);

        Assert.Equal(
            [
                typeof(ControlDelayPollingBackgroundService).FullName!,
                typeof(ControlTimerPollingBackgroundService).FullName!,
                typeof(ControlUndeclaredBackgroundService).FullName!,
            ],
            controlViolations.Select(violation => violation.Owner).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));

        var productionHosted = Production.SelectMany(assembly => HostedServices(assembly, "ArquitecturaBase.")).ToList();
        Assert.NotEmpty(productionHosted);

        var violations = HostedServiceViolations(Production, "ArquitecturaBase.", declaredChannelWorkers);
        Assert.True(
            violations.Count == 0,
            "Hosted services polling or undeclared:" + Environment.NewLine
            + string.Join(Environment.NewLine, violations.Select(item => $"{item.Owner}: {item.Reason}")));
    }

    [Fact]
    public void Application_services_only_wait_in_wolverine_rounds_or_declared_request_waits()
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
            "ArquitecturaBase.ArchitectureTests.BackgroundPolling.ApplicationControls.",
            controlAllowed);
        Assert.Equal([typeof(ControlPollingApplicationService).FullName!], controlViolations);

        var violations = ApplicationWaitViolations(ApplicationAssembly, "ArquitecturaBase.Application.", declaredRequestWaits);
        Assert.Empty(violations);
    }

    private static List<(string Owner, string Reason)> HostedServiceViolations(
        IEnumerable<Assembly> assemblies,
        string namespacePrefix,
        Dictionary<string, string> allowedChannelWorkers)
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
            var typeUses = CallSites.TypeUses(assembly);

            foreach (var (fullName, type) in hostedTypes)
            {
                if (calls.Any(call => call.Owner == fullName && call.DeclaringType == TaskType && call.Method == DelayMethod))
                {
                    violations.Add((fullName, "calls Task.Delay"));
                }

                if (typeUses.Any(use => use.Owner == fullName && use.Type == PeriodicTimerType))
                {
                    violations.Add((fullName, "uses PeriodicTimer"));
                }

                if (typeof(BackgroundService).IsAssignableFrom(type))
                {
                    var isOneShotStartup = type.Name.EndsWith("Startup", StringComparison.Ordinal);
                    var isDeclaredChannelReader = allowedChannelWorkers.ContainsKey(fullName)
                        && calls.Any(call => call.Owner == fullName && call.Method is "WaitToReadAsync" or "ReadAllAsync");

                    if (!isOneShotStartup && !isDeclaredChannelReader)
                    {
                        violations.Add((fullName, "is a long-lived BackgroundService outside *Startup and InMemoryChannelWorkers"));
                    }
                }
            }
        }

        return violations;
    }

    private static string[] ApplicationWaitViolations(
        Assembly assembly,
        string namespacePrefix,
        Dictionary<string, string> allowedRequestWaits)
    {
        var delayOwners = CallSites.Calls(assembly)
            .Where(call => call.Owner.StartsWith(namespacePrefix, StringComparison.Ordinal)
                && call.DeclaringType == TaskType
                && call.Method == DelayMethod)
            .Select(call => call.Owner);

        var timerOwners = CallSites.TypeUses(assembly)
            .Where(use => use.Owner.StartsWith(namespacePrefix, StringComparison.Ordinal)
                && use.Type == PeriodicTimerType)
            .Select(use => use.Owner);

        return
        [
            .. delayOwners
                .Where(owner => !owner.EndsWith("RoundService", StringComparison.Ordinal) && !allowedRequestWaits.ContainsKey(owner))
                .Concat(timerOwners)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    private static IEnumerable<Type> HostedServices(Assembly assembly, string namespacePrefix) =>
        assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                && (type.FullName?.StartsWith(namespacePrefix, StringComparison.Ordinal) ?? false)
                && typeof(IHostedService).IsAssignableFrom(type));

    private static Dictionary<string, string> DeclaredInMemoryChannelWorkers()
    {
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var contribution in ModuleTestContributions.All)
        {
            foreach (var (worker, reason) in contribution.InMemoryChannelWorkers)
            {
                declared.Add(worker, reason);
            }
        }

        return declared;
    }

    private static Dictionary<string, string> DeclaredRequestBoundWaits()
    {
        var declared = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var contribution in ModuleTestContributions.All)
        {
            foreach (var (service, reason) in contribution.RequestBoundWaitServices)
            {
                declared.Add(service, reason);
            }
        }

        return declared;
    }
}
