namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;

/// <summary>Corre los lados vencidos de la plataforma del robot de delegación de ARCA, cada paso en su scope (MW5, ADR 0039).</summary>
public interface IArcaPlatformRobotProcessor
{
    Task ProcessDuePlatformAsync(CancellationToken cancellationToken);
}
