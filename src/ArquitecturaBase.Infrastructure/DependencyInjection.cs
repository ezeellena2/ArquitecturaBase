using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Assistant;
using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Interfaces.Integrations.Security;
using ArquitecturaBase.Infrastructure.Emails;
using ArquitecturaBase.Infrastructure.Files;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Identity;
using ArquitecturaBase.Infrastructure.Identity.OpenIddict;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.LiveNotices;
using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Phones;
using ArquitecturaBase.Infrastructure.Security;
using ArquitecturaBase.Infrastructure.Assistant;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Infrastructure;

public static class DependencyInjection
{
    /// <summary>Nombre de la base en el AppHost: Aspire inyecta ConnectionStrings:appdb.</summary>
    public const string DatabaseConnectionName = "appdb";

    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        Func<string?, bool>? belongsToDisabledModule = null)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<IAssistantCapabilityExecutor, ScopedAssistantCapabilityExecutor>();

        // La base: contexto, interceptores, health check, unidad de trabajo, repositorios, lectores y seeders.
        services.AddPersistence(configuration);
        services.AddMessaging(configuration, belongsToDisabledModule);
        services.AddLiveNotices();
        services.AddJobs(configuration);
        services.AddCaching(configuration, environment);

        services.AddScoped<IOpenIddictTokenRevoker, OpenIddictTokenRevoker>();

        // N16: la retención de los datos del ingreso, con la poda de OpenIddict (job de Hangfire, MW6).
        services.AddScoped<IOpenIddictPruner, OpenIddictPruner>();
        services.AddSingleton<IdentityRetentionJob>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IHangfireRecurringJob, IdentityRetentionJob>(
            provider => provider.GetRequiredService<IdentityRetentionJob>()));

        services.AddOptions<LoginCodeHashOptions>()
            .BindConfiguration(LoginCodeHashOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddSingleton<ILoginCodeGenerator, LoginCodeGenerator>();
        services.AddSingleton<ILoginCodeHasher, LoginCodeHasher>();

        // Sin estado propio: usa la instancia única de libphonenumber, que carga las reglas de cada país una sola vez.
        services.AddSingleton<IPhoneNumberParser, LibPhoneNumberParser>();

        services.AddIdentityServices(configuration, environment);
        services.AddOpenIddictServer(configuration, environment);

        // El issuer de OpenIddict, para las direcciones que se arman sin un pedido del navegador (el botón de las invitaciones).
        services.AddSingleton<IPublicOrigin, PublicOrigin>();

        services.AddEmails(configuration, environment);
        services.AddFileStorage();

        return services;
    }
}
