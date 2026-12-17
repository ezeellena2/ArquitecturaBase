using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Channels;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Services;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Validation;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases;

public static class ExternalDatabasesApplicationRegistration
{
    public static IServiceCollection AddExternalDatabasesApplication(this IServiceCollection services)
    {
        services.AddOptions<SqlMcpCatalog>().BindConfiguration("ExternalDatabases:SqlMcp")
            .Validate(x => x.IsValid(), "Configure a valid SQL MCP count source.").ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantCapabilitySource, SqlMcpCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionCatalogSource, ExternalDatabasesPermissionCatalogSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClientCapabilitySource, ExternalDatabasesClientCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ListExternalDatabasesRequest>, ListExternalDatabasesRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<SaveExternalDatabaseRequest>, SaveExternalDatabaseRequestValidator>());
        services.TryAddScoped<IExternalDatabaseService, ExternalDatabaseService>();
        return services;
    }
}
