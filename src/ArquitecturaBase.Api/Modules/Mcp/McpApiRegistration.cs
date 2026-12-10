using System.Threading.RateLimiting;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Modules.Mcp;

public static class McpApiRegistration
{
    public const string DiscoverPolicy = "mcp-discover";

    public static IServiceCollection AddMcpApi(this IServiceCollection services)
    {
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
}
