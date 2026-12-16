namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>Recuperación al arrancar, sin cambios de negocio que confirmar.</summary>
internal sealed class StartupSignal(DispatchStore store)
{
    internal Task PublishAsync<T>(T message) where T : class =>
        store.EnqueueAsync(message, null, null, CancellationToken.None);
}
