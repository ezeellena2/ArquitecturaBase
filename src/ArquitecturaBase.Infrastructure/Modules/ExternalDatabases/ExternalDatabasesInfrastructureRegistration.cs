using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Caching;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Persistence.Repositories;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases;

public static class ExternalDatabasesInfrastructureRegistration
{
    public static IServiceCollection AddExternalDatabasesInfrastructure(this IServiceCollection services)
    {
        services.AddOptions<ExternalDatabasesSecretProtectionOptions>().BindConfiguration("ExternalDatabases:SecretProtection")
            .Validate(settings => settings.IsValid(), "Configure a separate external databases encryption key ring.").ValidateOnStart();
        services.AddOptions<ExternalDatabaseTargetOptions>().BindConfiguration("ExternalDatabases")
            .Validate(settings => settings.IsValid(), "Configure a valid external database tunnel port range and allowed hosts.").ValidateOnStart();

        services.TryAddSingleton<ExternalDatabasesKeyRing>();
        services.TryAddSingleton<IExternalDatabasePasswordProtector>(provider => provider.GetRequiredService<ExternalDatabasesKeyRing>());
        services.TryAddSingleton<ExternalDatabaseTargetPolicy>();
        services.TryAddSingleton<IExternalDatabaseTargetPolicy>(provider => provider.GetRequiredService<ExternalDatabaseTargetPolicy>());
        services.TryAddSingleton<SqlClientExternalDatabaseConnector>();
        services.TryAddSingleton<IExternalDatabaseTester>(provider => provider.GetRequiredService<SqlClientExternalDatabaseConnector>());
        services.TryAddScoped<IExternalQuerySession, SqlClientExternalQuerySession>();
        services.TryAddScoped<IExternalDataSession, SqlClientExternalDataSession>();
        services.Replace(ServiceDescriptor.Scoped<IExternalDataCache, ExternalDataCache>());
        services.TryAddScoped<IExternalDatabaseRepository, ExternalDatabaseRepository>();
        services.TryAddScoped<IExternalDatabaseReader, ExternalDatabaseReader>();
        return services;
    }
}
