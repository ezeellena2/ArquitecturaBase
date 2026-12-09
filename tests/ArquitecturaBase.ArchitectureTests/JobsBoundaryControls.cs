using Hangfire;
using Hangfire.Logging;

namespace ArquitecturaBase.ArchitectureTests.Jobs;

// Casos de control para JobsBoundaryTests: sólo se inspecciona su IL; ninguno se ejecuta.

internal static class ControlJobStorageCurrentCaller
{
    public static JobStorage Read() => JobStorage.Current;
}

internal static class ControlGlobalConfigurationCaller
{
    public static IGlobalConfiguration Read() => GlobalConfiguration.Configuration;
}

internal static class ControlGlobalJobFiltersCaller
{
    public static Hangfire.Common.JobFilterCollection Read() => GlobalJobFilters.Filters;
}

internal static class ControlStaticRecurringJobCaller
{
    public static void Remove() => RecurringJob.RemoveIfExists("obsolete");
}

internal static class ControlStaticLogProviderCaller
{
    public static void Overwrite(ILogProvider provider) => LogProvider.SetCurrentLogProvider(provider);
}
