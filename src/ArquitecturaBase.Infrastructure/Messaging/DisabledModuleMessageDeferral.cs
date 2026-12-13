using Wolverine;
using Wolverine.Runtime;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// ADR 0040 (AB-345): el aviso durable de un módulo apagado que vence queda en su misma cola, estacionado en
/// <see cref="ParkedUntil"/>: ninguna revisión de 30 s lo vuelve a tomar mientras el módulo siga apagado, así que en reposo no
/// cuesta escrituras ni líneas de log. <see cref="DisabledModuleMessagesStartup"/> lo suelta al arrancar con su módulo prendido,
/// y su handler lo procesa una vez.
/// </summary>
internal sealed class DisabledModuleMessageDeferral(Func<string?, bool> belongsToDisabledModule) : IMissingHandler
{
    /// <summary>Más allá de cualquier programación real: un aviso estacionado se reconoce por esta hora.</summary>
    public static readonly DateTimeOffset ParkedUntil = new(9999, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public async ValueTask HandleAsync(IEnvelopeLifecycle context, IWolverineRuntime runtime)
    {
        if (!belongsToDisabledModule(context.Envelope?.MessageType))
        {
            return;
        }

        // The durable inbox reschedules the same envelope, so it remains pending across a restart.
        await context.ReScheduleAsync(ParkedUntil);
    }
}
