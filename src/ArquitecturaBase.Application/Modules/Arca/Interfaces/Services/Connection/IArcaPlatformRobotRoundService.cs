namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;

/// <summary>Conduce una vuelta del lado de la plataforma del robot de ARCA y devuelve cuándo programar la próxima revisión (MW5, ADR 0039).</summary>
public interface IArcaPlatformRobotRoundService
{
    Task<TimeSpan?> RunAsync(CancellationToken cancellationToken);
}
