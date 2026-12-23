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
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionCatalogSource, ExternalDatabasesPermissionCatalogSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClientCapabilitySource, ExternalDatabasesClientCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ListExternalDatabasesRequest>, ListExternalDatabasesRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<SaveExternalDatabaseRequest>, SaveExternalDatabaseRequestValidator>());
        services.TryAddScoped<IExternalDatabaseService, ExternalDatabaseService>();
        services.TryAddScoped<IExternalDatabaseVerificationService>(provider => provider.GetRequiredService<IExternalDatabaseService>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantCapabilitySource, ExternalQueryCapabilitySource>());
        services.Replace(ServiceDescriptor.Scoped<IExternalDataReader, ExternalDataReader>());
        return services;
    }
}
