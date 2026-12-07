using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Domain.Settings;

// Casos de control de MessagingBoundaryTests: viven solo en este ensamblado de tests, en una carpeta Messaging de mentira.
namespace ArquitecturaBase.ArchitectureTests.Messaging;

public sealed record ControlTouched(Guid ControlId, BrandImageKind Kind, int Attempt);

public sealed record ControlNamed(Guid ControlId, string Name);

/// <summary>Bien: inyecta una interfaz de servicio, recibe sólo ids y hace una llamada.</summary>
public sealed class ControlTouchedHandler(IBrandImageService service)
{
    public Task HandleAsync(ControlTouched message, CancellationToken cancellationToken) =>
        service.OpenAsync(message.Kind, cancellationToken);
}

/// <summary>Mal: el mensaje lleva un texto.</summary>
public sealed class ControlNamedHandler(IBrandImageService service)
{
    public Task HandleAsync(ControlNamed message, CancellationToken cancellationToken) =>
        service.OpenAsync(default, cancellationToken);
}

/// <summary>Mal: resuelve servicios por su cuenta en lugar de inyectar uno.</summary>
public sealed class ControlResolvingHandler(IServiceProvider services)
{
    public object? Handle(ControlTouched message) => services.GetService(typeof(IBrandImageService));
}
