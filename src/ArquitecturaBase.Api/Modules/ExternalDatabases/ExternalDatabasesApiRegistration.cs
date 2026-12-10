using System.Threading.RateLimiting;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using Microsoft.AspNetCore.RateLimiting;

namespace ArquitecturaBase.Api.Modules.ExternalDatabases;

public static class ExternalDatabasesApiRegistration
{
    public const string TestPolicy = "external-databases-test";

    public static IServiceCollection AddExternalDatabasesApi(this IServiceCollection services)
    {
        services.Configure<RateLimiterOptions>(options => options.AddPolicy(TestPolicy, context =>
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
