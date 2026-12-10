using Wolverine;
using Wolverine.Runtime;

namespace ArquitecturaBase.Infrastructure.Messaging;

internal sealed class DisabledModuleMessageDeferral(Func<string?, bool> belongsToDisabledModule, TimeProvider timeProvider) : IMissingHandler
{
    public async ValueTask HandleAsync(IEnvelopeLifecycle context, IWolverineRuntime runtime)
    {
        if (!belongsToDisabledModule(context.Envelope?.MessageType))
        {
            return;
        }

        // The durable inbox reschedules the same envelope, so it remains pending across a restart.
        await context.ReScheduleAsync(timeProvider.GetUtcNow() + runtime.Options.Durability.ScheduledJobPollingTime);
    }
}
