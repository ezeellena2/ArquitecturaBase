using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Authorization;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Mcp.Services;

internal sealed class McpPublishedReadService(IUserReader users, IPermissionReader permissions, IPermissionCatalog catalog,
    IMcpManagementClient management, IOptions<McpSettings> options) : IMcpPublishedReadService
{
    public async Task<bool> CanAccessAsync(Guid userId, string resource, CancellationToken cancellationToken) =>
        (await AuthorizedAsync(userId, resource, cancellationToken)).Count > 0;

    public async Task<IReadOnlyList<McpPublishedToolResponse>> ListAsync(Guid userId, string resource, CancellationToken cancellationToken) =>
        [.. (await AuthorizedAsync(userId, resource, cancellationToken)).Select(read => read.Tool)];

    public async Task<string?> CallAsync(Guid userId, string resource, string toolName, JsonElement arguments, CancellationToken cancellationToken)
    {
        if (arguments.ValueKind != JsonValueKind.Object || arguments.GetPropertyCount() != 0)
            return null;

        var allowed = await AuthorizedAsync(userId, resource, cancellationToken);
        if (allowed.SingleOrDefault(read => read.Tool.Name == toolName) is not { } selected)
            return null;

        string? result;
        if (selected.Management is { } read)
        {
            await using var session = await management.OpenAsync(cancellationToken);
            if (session is null || !await StillAllowedAsync())
                return null;

            result = await session.ReadAsync(read, cancellationToken);
        }
        else
        {
            result = JsonSerializer.Serialize(await users.FindSummaryAsync(cancellationToken), JsonSerializerOptions.Web);
        }

        return result is not null && await StillAllowedAsync() ? result : null;

        async Task<bool> StillAllowedAsync() =>
            (await CurrentPermissionsAsync(userId, cancellationToken))?.Contains(selected.Management?.Permission ?? Permissions.Users.Read) == true;
    }

    private async Task<IReadOnlyList<Read>> AuthorizedAsync(Guid userId, string resource, CancellationToken cancellationToken)
    {
        var published = options.Value.Published;
        var granted = await CurrentPermissionsAsync(userId, cancellationToken);
        if (granted is null)
            return [];

        if (resource == "arquitecturabase" && published.UserSummary && granted.Contains(Permissions.Users.Read))
            return [new(new("user_summary", McpTexts.Get("PublishedSummary")), null)];

        if (resource != "gestion" || published.Management is not { Length: > 0 and <= McpSettings.MaximumDiscoveredTools } reads)
            return [];

        var description = McpTexts.Get("PublishedManagement");
        return [.. reads.Where(read => read is not null)
            .GroupBy(read => read.Name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() == 1)
            .Select(group => group.Single())
            .Where(read => read.IsValid() && granted.Contains(read.Permission))
            .Select(read => new Read(new(read.Name, DisplayNumbers.Format(CultureInfo.CurrentUICulture.Name, description,
                McpManagementRead.RowLimit, read.Entity, string.Join(", ", read.Columns))), read))];
    }

    private async Task<IReadOnlySet<string>?> CurrentPermissionsAsync(Guid userId, CancellationToken cancellationToken)
    {
        // FindByIdAsync memoizes the account for the HTTP scope. Revocation must also take effect within this request.
        var account = await users.FindDetailAsync(userId, cancellationToken);
        if (account is not { IsActive: true } ||
            !(account.EmailConfirmed && !string.IsNullOrWhiteSpace(account.Email) ||
              account.PhoneNumberConfirmed && !string.IsNullOrWhiteSpace(account.PhoneNumber)))
            return null;

        return catalog.Effective(await permissions.ListPermissionsForUserAsync(userId, cancellationToken));
    }

    private sealed record Read(McpPublishedToolResponse Tool, McpManagementRead? Management);
}
