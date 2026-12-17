using System.Threading.RateLimiting;
using ArquitecturaBase.Api.Authentication;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Models.Auth;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Modules.Mcp;

public static class McpApiRegistration
{
    public const string DiscoverPolicy = "mcp-discover";

    public static IServiceCollection AddMcpApi(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration.GetValue<bool>("Mcp:Published:UserSummary"))
            RegisterResource(services, configuration, "arquitecturabase");
        if (configuration.GetSection("Mcp:Published:Management").GetChildren().Any())
            RegisterResource(services, configuration, "gestion");
        services.AddScoped<IDelegatedAccess, PublishedAccess>();
        services.Configure<RateLimiterOptions>(options => options.AddPolicy(DiscoverPolicy, context =>
        {
            var operatorId = context.RequestServices.GetRequiredService<ICurrentUser>().UserId;
            return RateLimitPartition.GetFixedWindowLimiter(
                operatorId?.ToString() ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 6,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                });
        }));
        return services;
    }

    private static void RegisterResource(IServiceCollection services, IConfiguration configuration, string resource)
    {
        if (!Uri.TryCreate(configuration["Authentication:Issuer"], UriKind.Absolute, out var issuer) ||
            issuer.Scheme != Uri.UriSchemeHttps || issuer.AbsolutePath != "/" ||
            issuer.UserInfo.Length + issuer.Query.Length + issuer.Fragment.Length != 0)
            throw new InvalidOperationException("Published resources require an HTTPS issuer origin.");

        var client = new DelegatedClient("claude-" + resource, "Claude",
            new Uri("https://claude.ai/api/mcp/auth_callback"), resource, new Uri(issuer, "/mcp/" + resource), resource + ".read");
        services.AddSingleton(client);
        services.AddOpenIddict().AddServer(options =>
            options.RegisterResources(client.Audience).RegisterScopes(client.Scope));
    }

    private sealed class PublishedAccess(IMcpPublishedReadService reads) : IDelegatedAccess
    {
        public Task<bool> CanAccessAsync(Guid userId, DelegatedClient client, CancellationToken cancellationToken) =>
            reads.CanAccessAsync(userId, client.Resource, cancellationToken);
    }
}
