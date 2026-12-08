using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Domain.Authorization;
using Hangfire;
using Hangfire.Dashboard;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;

namespace ArquitecturaBase.Api.Hosting;

/// <summary>
/// Panel <c>/hangfire</c> (ADR 0039, punto 8, H9): autentica la cookie del mismo origen
/// (<see cref="IdentityConstants.ApplicationScheme"/>, validada contra <c>SecurityStamp</c> en cada pedido), exige el permiso
/// <see cref="Permissions.Settings.Manage"/> y valida antifalsificación (<c>__Host-</c>, <c>SameSite=Strict</c>) en todo
/// <c>POST</c>, sin tokens en la URL. Con <c>RequireAuthorization</c> no cae en el límite anónimo de <c>GlobalRequestLimits</c>.
/// </summary>
internal static class HangfireDashboardExtensions
{
    public const string PathPrefix = "/hangfire";
    public const string AntiforgeryCookieName = "__Host-ArquitecturaBase.Antiforgery";

    public static IServiceCollection AddHangfireDashboardAntiforgery(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Hangfire.AspNetCore valida CSRF en cada POST sólo cuando IAntiforgery está registrado en DI. El prefijo __Host- con
        // Path="/" y Secure impide cookie-tossing desde subdominios hermanos (<cliente>.<dominio>, PR6), aunque MapHangfireDashboard
        // mueva "/hangfire" a Request.PathBase.
        services.AddAntiforgery(options =>
        {
            options.Cookie.Name = AntiforgeryCookieName;
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.Cookie.SameSite = SameSiteMode.Strict;
        });

        return services;
    }

    public static IEndpointConventionBuilder MapProtectedHangfireDashboard(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var policy = new AuthorizationPolicyBuilder(IdentityConstants.ApplicationScheme)
            .RequireAuthenticatedUser()
            .AddRequirements(new PermissionRequirement([Permissions.Settings.Manage]))
            .Build();

        var options = new DashboardOptions
        {
            Authorization = [new AuthenticatedDashboardAuthorizationFilter()],
            StatsPollingInterval = 15_000,
            DisplayStorageConnectionString = false,
        };

        return app.MapHangfireDashboard(PathPrefix, options, app.Services.GetRequiredService<JobStorage>())
            .RequireAuthorization(policy);
    }

    private sealed class AuthenticatedDashboardAuthorizationFilter : IDashboardAuthorizationFilter
    {
        public bool Authorize(DashboardContext context) =>
            context.GetHttpContext().User.Identity?.IsAuthenticated == true;
    }
}
