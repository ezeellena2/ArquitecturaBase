using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Settings;
using ArquitecturaBase.Infrastructure.Persistence.Interceptors;
using ArquitecturaBase.Infrastructure.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Persistence.Repositories;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using ArquitecturaBase.Infrastructure.Persistence.WorkNotices;
using ArquitecturaBase.Infrastructure.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Infrastructure.Persistence;

/// <summary>
/// Todo lo de la base del núcleo en un solo lugar: el contexto con sus interceptores, el health check, la unidad de
/// trabajo, los repositorios, los lectores y los seeders. Es el único del núcleo que nombra sus clases concretas; un
/// módulo opcional registra las suyas en su propio registro de Infrastructure (lo verifica PersistenceRegistrationTests).
/// Data Protection, el caché y el revocador de tokens usan la base pero no son persistencia: se registran con lo suyo.
/// </summary>
internal static class PersistenceRegistration
{
    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        // El orden importa: primero el soft delete convierte el borrado en modificación y después se audita.
        services.AddScoped<ISaveChangesInterceptor, SoftDeleteInterceptor>();
        services.AddScoped<ISaveChangesInterceptor, AuditableEntityInterceptor>();

        // Al final, el aviso a los workers (ADR 0038): mira lo que dejaron los dos anteriores. La conexión que escucha
        // despierta a los workers de cada trabajo avisado.
        services.AddScoped<ISaveChangesInterceptor, WorkNoticeInterceptor>();
        services.AddSingleton<WorkWakeUps>();
        services.AddHostedService<WorkNoticeListener>();

        // Única configuración del DbContext. Los tests de integración reutilizan estas opciones y solo cambian
        // el tipo de contexto y la cadena de conexión: lo que se agregue acá (por ejemplo, OpenIddict) también llega a ellos.
        services.AddDbContext<ApplicationDbContext>((serviceProvider, options) => options
            .UseNpgsql(GetConnectionString(configuration))
            .UseOpenIddict<Guid>()
            .AddInterceptors(serviceProvider.GetServices<ISaveChangesInterceptor>()));

        // Readiness: sin la base no hay nada que responder. Va sin el tag "live" a propósito, para que una base
        // caída no marque el proceso como muerto y el orquestador lo reinicie en cadena sin arreglar nada. En Npgsql,
        // CanConnectAsync corre un SELECT 1 con una conexión del pool (N6; lo fija HealthCheckTests).
        services.AddHealthChecks().AddDbContextCheck<ApplicationDbContext>("database");

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IStoredFileRepository, StoredFileRepository>();
        services.AddScoped<IStoredFileReader, StoredFileReader>();

        services.AddScoped<ILoginCodeRepository, LoginCodeRepository>();
        services.AddScoped<ILoginAuditRepository, LoginAuditRepository>();
        services.AddScoped<IAdministrativeChangeRepository, AdministrativeChangeRepository>();
        services.AddScoped<IIdentityRetentionRepository, IdentityRetentionRepository>();
        services.AddScoped<ILoginLinkRepository, LoginLinkRepository>();
        services.AddScoped<IUserInvitationRepository, UserInvitationRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IRoleRepository, RoleRepository>();
        services.AddScoped<ISystemSettingsRepository, SystemSettingsRepository>();
        services.AddScoped<IRoleReader, RoleReader>();
        services.AddScoped<ISystemSettingsReader, SystemSettingsReader>();
        services.AddScoped<IUserReader, UserReader>();
        services.AddScoped<IUserInvitationReader, UserInvitationReader>();
        services.AddScoped<IPermissionReader, PermissionReader>();

        // Solo las usa SystemSettingsSeeder, que crea la fila de ajustes con Registration:Mode. El binder acepta
        // cualquier número como enum (Registration__Mode=5): sin este chequeo, el seed lo escribiría en la base.
        services.AddOptions<RegistrationOptions>()
            .BindConfiguration(RegistrationOptions.SectionName)
            .ValidateDataAnnotations()
            .Validate(
                options => Enum.IsDefined(options.Mode),
                $"Registration:Mode must be one of {string.Join(", ", Enum.GetNames<RegistrationMode>())}.")
            .ValidateOnStart();

        services.AddScoped<RoleSeeder>();
        services.AddScoped<SystemSettingsSeeder>();
        services.AddScoped<OpenIddictSeeder>();
        services.AddScoped<DatabaseSeeder>();
        services.AddScoped<DataProtectionKeySeeder>();
        services.AddScoped<IDeliveryRepository, DeliveryRepository>();

        return services;
    }

    internal static string GetConnectionString(IConfiguration configuration) =>
        configuration.GetConnectionString(DependencyInjection.DatabaseConnectionName)
        ?? throw new InvalidOperationException(
            $"Missing connection string 'ConnectionStrings:{DependencyInjection.DatabaseConnectionName}'. Start the API from the AppHost.");
}
