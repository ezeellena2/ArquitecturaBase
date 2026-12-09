using System.Reflection;
using ArquitecturaBase.ArchitectureTests.Jobs;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// ADR 0039 (MW6 y MW7, H2): en Hangfire todo almacenamiento, filtro y agenda recurrente entra por contenedor de DI, nunca por
/// estado estático de proceso (<c>JobStorage.Current</c>, <c>GlobalConfiguration.Configuration</c>, <c>GlobalJobFilters.Filters</c>
/// ni <c>RecurringJob.*</c>), que se pisaría entre hosts paralelos. El único punto autorizado para instalar el proveedor estático
/// multiplexado de logs de Hangfire es <c>ResilientHangfireLogProvider</c>.
/// </summary>
public sealed class JobsBoundaryTests
{
    private const string ResilientLogProvider = "ArquitecturaBase.Infrastructure.Jobs.ResilientHangfireLogProvider";

    private static readonly Assembly[] Production =
    [
        Assembly.Load("ArquitecturaBase.Application"),
        Assembly.Load("ArquitecturaBase.Infrastructure"),
        Assembly.Load("ArquitecturaBase.Api"),
    ];

    [Fact]
    public void Production_code_never_touches_Hangfire_process_global_storage_filters_configuration_or_recurring_jobs()
    {
        var controlViolations = GlobalStateViolations(
            [typeof(JobsBoundaryTests).Assembly],
            "ArquitecturaBase.ArchitectureTests.Jobs.");

        Assert.Equal(
            [
                typeof(ControlGlobalConfigurationCaller).FullName!,
                typeof(ControlGlobalJobFiltersCaller).FullName!,
                typeof(ControlJobStorageCurrentCaller).FullName!,
                typeof(ControlStaticLogProviderCaller).FullName!,
                typeof(ControlStaticRecurringJobCaller).FullName!,
            ],
            controlViolations);

        var violations = GlobalStateViolations(Production, "ArquitecturaBase.");
        Assert.Empty(violations);
    }

    private static string[] GlobalStateViolations(IEnumerable<Assembly> assemblies, string namespacePrefix) =>
    [
        .. assemblies
            .SelectMany(CallSites.Calls)
            .Where(call => call.Owner.StartsWith(namespacePrefix, StringComparison.Ordinal) && IsForbiddenGlobalCall(call))
            .Select(call => call.Owner)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    private static bool IsForbiddenGlobalCall(CallSites.Call call) =>
        (call.DeclaringType == "Hangfire.JobStorage" && call.Method is "get_Current" or "set_Current")
        || (call.DeclaringType == "Hangfire.GlobalConfiguration" && call.Method == "get_Configuration")
        || (call.DeclaringType == "Hangfire.GlobalJobFilters" && call.Method == "get_Filters")
        || call.DeclaringType == "Hangfire.RecurringJob"
        || (call.DeclaringType == "Hangfire.Logging.LogProvider"
            && call.Method == "SetCurrentLogProvider"
            && call.Owner != ResilientLogProvider);
}
