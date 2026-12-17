using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Domain.Authorization;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Application.Modules.Mcp.Services;

internal sealed class McpPublishedReadService(IUserReader users, IPermissionReader permissions, IPermissionCatalog catalog,
    IOptions<McpSettings> options) : IMcpPublishedReadService
{
    private const string SummaryTool = "user_summary";

    public async Task<bool> CanAccessAsync(Guid userId, string resource, CancellationToken cancellationToken)
    {
        if (resource != McpPublishedSettings.Resource || !options.Value.Published.UserSummary)
            return false;

        // FindByIdAsync memoizes the account for the HTTP scope. Revocation must take effect within this request.
        var account = await users.FindDetailAsync(userId, cancellationToken);
        if (account is not { IsActive: true } ||
            !(account.EmailConfirmed && !string.IsNullOrWhiteSpace(account.Email) ||
              account.PhoneNumberConfirmed && !string.IsNullOrWhiteSpace(account.PhoneNumber)))
            return false;

        var grants = await permissions.ListPermissionsForUserAsync(userId, cancellationToken);
        return catalog.Effective(grants).Contains(Permissions.Users.Read);
    }

    public async Task<JsonElement?> ListAsync(Guid userId, string resource, CancellationToken cancellationToken)
    {
        if (!await CanAccessAsync(userId, resource, cancellationToken)) return null;

        return JsonSerializer.SerializeToElement(new
        {
            tools = new[] { new
            {
                name = SummaryTool, description = McpTexts.Get("PublishedSummary"),
                inputSchema = new { type = "object", properties = new { }, additionalProperties = false },
                annotations = new { readOnlyHint = true, destructiveHint = false },
            } },
        });
    }

    public async Task<JsonElement?> CallAsync(Guid userId, string resource, string toolName, JsonElement arguments, CancellationToken cancellationToken)
    {
        if (toolName != SummaryTool || arguments.ValueKind != JsonValueKind.Object || arguments.GetPropertyCount() != 0 ||
            !await CanAccessAsync(userId, resource, cancellationToken))
            return null;

        var summary = await users.FindSummaryAsync(cancellationToken);
        if (!await CanAccessAsync(userId, resource, cancellationToken)) return null;

        var text = JsonSerializer.Serialize(summary, JsonSerializerOptions.Web);
        return JsonSerializer.SerializeToElement(new { content = new[] { new { type = "text", text } }, isError = false });
    }
}
