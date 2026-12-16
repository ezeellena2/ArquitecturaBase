using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using RabbitMQ.Client;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>RabbitMQ es el único transporte. Una configuración incompleta impide el arranque.</summary>
internal static class MessagingRegistration
{
    public static IServiceCollection AddMessaging(this IServiceCollection services, IConfiguration configuration)
    {
        if (configuration["Messaging:Transport"] is { } transport &&
            !string.Equals(transport, "RabbitMQ", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Only RabbitMQ is supported.");

        var connectionString = PersistenceRegistration.GetConnectionString(configuration);
        services.AddScoped<StartupSignal>();
        services.AddScoped<MessageOutbox>();
        services.AddScoped<IMessageOutbox>(serviceProvider => serviceProvider.GetRequiredService<MessageOutbox>());

        if (!Guid.TryParse(configuration["Messaging:Origin"], out var origin) || origin == Guid.Empty ||
            !Uri.TryCreate(configuration.GetConnectionString("rabbitmq"), UriKind.Absolute, out var uri) ||
            uri.Scheme is not ("amqp" or "amqps"))
            throw new InvalidOperationException("RabbitMQ requires Messaging:Origin and ConnectionStrings:rabbitmq.");

        services.AddSingleton(new ConnectionFactory { Uri = uri, AutomaticRecoveryEnabled = false });
        services.AddSingleton(provider => new DispatchStore(connectionString, origin,
            provider.GetServices<DispatchRoute>(), TimeProvider.System, provider.GetServices<ScheduleInput>()));
        services.AddSingleton<RabbitDelivery>();
        services.AddSingleton<RabbitDispatch>();
        services.AddHostedService(provider => provider.GetRequiredService<RabbitDispatch>());
        services.AddHealthChecks().AddCheck<RabbitDispatch>("rabbitmq", failureStatus: HealthStatus.Degraded);
        return services;
    }
}
