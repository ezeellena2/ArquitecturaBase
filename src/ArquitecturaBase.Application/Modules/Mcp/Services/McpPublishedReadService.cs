using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Modules.Mcp;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Mcp.Services;

internal sealed class McpPublishedReadService(IUserReader users, IPermissionReader permissions, IPermissionCatalog catalog,
    IMcpManagementClient management, IOptions<McpSettings> options) : IMcpPublishedReadService
{
    public async Task<bool> CanAccessAsync(Guid userId, string resource, CancellationToken cancellationToken)
    {
        var published = options.Value.Published;
        var permission = resource switch
        {
            "arquitecturabase" when published.UserSummary => Permissions.Users.Read,
            "gestion" when published.Management => McpPermissions.Query,
            _ => null,
        };
        return permission is not null && (await CurrentPermissionsAsync(userId, cancellationToken))?.Contains(permission) == true;
    }

    public async Task<JsonElement?> ListAsync(Guid userId, string resource, CancellationToken cancellationToken)
    {
        if (!await CanAccessAsync(userId, resource, cancellationToken)) return null;
        if (resource == "gestion")
        {
            await using var session = await management.OpenAsync(cancellationToken);
            if (session is null) return null;
            var list = await session.ListAsync(cancellationToken);
            return await CanAccessAsync(userId, resource, cancellationToken) ? list : null;
        }

        return JsonSerializer.SerializeToElement(new
        {
            tools = new[] { new
            {
                name = "user_summary", description = McpTexts.Get("PublishedSummary"),
                inputSchema = new { type = "object", properties = new { }, additionalProperties = false },
                annotations = new { readOnlyHint = true, destructiveHint = false },
            } },
        });
    }

    public async Task<JsonElement?> CallAsync(Guid userId, string resource, string toolName, JsonElement arguments, CancellationToken cancellationToken)
    {
        if (arguments.ValueKind != JsonValueKind.Object || !await CanAccessAsync(userId, resource, cancellationToken))
            return null;

        JsonElement? result;
        if (resource == "gestion")
        {
            if (!McpPublishedSettings.IsManagementRead(toolName)) return null;
            await using var session = await management.OpenAsync(cancellationToken);
            if (session is null || !await CanAccessAsync(userId, resource, cancellationToken)) return null;
            result = await session.CallAsync(toolName, arguments, cancellationToken);
        }
        else
        {
            if (toolName != "user_summary" || arguments.GetPropertyCount() != 0) return null;
            var text = JsonSerializer.Serialize(await users.FindSummaryAsync(cancellationToken), JsonSerializerOptions.Web);
            result = JsonSerializer.SerializeToElement(new { content = new[] { new { type = "text", text } }, isError = false });
        }

        return result is not null && await CanAccessAsync(userId, resource, cancellationToken) ? result : null;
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

}
