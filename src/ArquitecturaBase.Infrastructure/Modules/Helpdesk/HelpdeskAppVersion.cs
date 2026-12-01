using System.Reflection;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// The commit that Source Link appends after the «+» of the informational version of the host (the Api). Without it, the
/// informational version itself. Read once.
/// </summary>
internal sealed class HelpdeskAppVersion : IHelpdeskAppVersion
{
    public string Version { get; } = Of(Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

    internal static string Of(string? informationalVersion)
    {
        var version = informationalVersion ?? "";
        var plus = version.IndexOf('+', StringComparison.Ordinal);
        var commit = plus < 0 ? version : version[(plus + 1)..];
        return commit.Length <= HelpdeskRequest.MaxAppVersionLength ? commit : commit[..HelpdeskRequest.MaxAppVersionLength];
    }
}
