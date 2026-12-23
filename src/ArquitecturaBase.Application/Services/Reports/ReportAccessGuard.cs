using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Domain.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Services.Reports;

/// <summary>A report of the installation that the current account can see, and whether it can export it.</summary>
internal sealed record ReportAccess(IReportSource Source, Guid UserId, bool CanExport);

/// <summary>
/// Finds a report by its key and asks for its permissions, which are its own: the route is the same for all of them, so it cannot
/// name one.
/// </summary>
internal sealed class ReportAccessGuard(IEnumerable<IReportSource> sources, ICurrentUser currentUser, IPermissionService permissions)
{
    /// <summary>The ones the current account can see.</summary>
    public async Task<Result<IReadOnlyList<IReportSource>>> ListAsync(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId) return ReportErrors.Forbidden;
        var granted = await permissions.GetPermissionsAsync(userId, cancellationToken);
        return sources.Where(source => granted.Contains(source.ViewPermission)).ToArray();
    }

    public async Task<Result<ReportAccess>> CheckAsync(string key, bool export, CancellationToken cancellationToken)
    {
        // Two reports with the same key are a mistake of composition: Single fails and says it.
        if (sources.SingleOrDefault(source => string.Equals(source.Key, key, StringComparison.Ordinal)) is not { } source) return ReportErrors.NotFound;
        if (currentUser.UserId is not { } userId) return ReportErrors.Forbidden;
        var granted = await permissions.GetPermissionsAsync(userId, cancellationToken);
        if (!granted.Contains(source.ViewPermission)) return ReportErrors.Forbidden;
        var canExport = granted.Contains(source.ExportPermission);
        return export && !canExport ? ReportErrors.Forbidden : new ReportAccess(source, userId, canExport);
    }
}
