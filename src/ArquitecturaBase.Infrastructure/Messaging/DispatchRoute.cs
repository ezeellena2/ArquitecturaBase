using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Infrastructure.Messaging;

internal sealed record NextDispatch(string Body, TimeSpan Delay, string? ReuseReadyQueue = null);

internal sealed record DispatchRoute(
    Type MessageType,
    Type HandlerType,
    string Name,
    bool Consume,
    int Partitions,
    int Capacity,
    bool ReuseReadySignal,
    Func<object, int> Partition,
    Func<IServiceProvider, string, CancellationToken, Task<NextDispatch?>> Invoke)
{
    internal string Queue(int index) => Partitions == 1 ? Name : $"{Name}-{index:D2}";
}

internal static class DispatchRegistration
{
    internal static void AddNotification<T, THandler>(
        this IServiceCollection services, string name, bool consume, Func<THandler, T, CancellationToken, Task> handle)
        where T : class
        where THandler : class =>
        services.AddDispatch<T, THandler>(name, consume, async (handler, message, ct) =>
        {
            await handle(handler, message, ct);
            return null;
        });

    internal static void AddDispatch<T, THandler>(
        this IServiceCollection services, string name, bool consume, Func<THandler, T, CancellationToken, Task<TimeSpan?>> handle,
        int capacity = 1, int partitions = 1, Func<T, Guid>? key = null, bool reuseReadySignal = false,
        Func<T, T>? continuation = null)
        where T : class
        where THandler : class
    {
        if (reuseReadySignal && (capacity != 1 || partitions != 1))
            throw new InvalidOperationException("Reusing a ready signal requires one sequential queue.");

        // Un módulo puede registrarse varias veces en el mismo contenedor. Cada tipo tiene un único destino.
        var existing = services.Where(service => service.ServiceType == typeof(DispatchRoute))
            .Select(service => service.ImplementationInstance).OfType<DispatchRoute>()
            .SingleOrDefault(route => route.MessageType == typeof(T));
        if (existing is not null)
        {
            if (existing.HandlerType != typeof(THandler) || existing.Name != name || existing.Consume != consume ||
                existing.Partitions != partitions || existing.Capacity != capacity || existing.ReuseReadySignal != reuseReadySignal)
                throw new InvalidOperationException($"Conflicting dispatch registrations for {typeof(T).Name}.");
            return;
        }

        async Task<NextDispatch?> Invoke(IServiceProvider provider, string body, CancellationToken ct)
        {
            var message = JsonSerializer.Deserialize<T>(body) ?? throw new JsonException();
            var delay = await handle(ActivatorUtilities.CreateInstance<THandler>(provider), message, ct);
            if (delay is null) return null;

            var next = continuation is null ? body : JsonSerializer.Serialize(continuation(message));
            return delay <= TimeSpan.Zero
                ? new NextDispatch(next, TimeSpan.Zero, reuseReadySignal ? name : null)
                : new NextDispatch(next, delay.Value);
        }

        // GetHashCode no es un contrato entre procesos. El último byte de un Guid v7 es aleatorio.
        int Partition(object value) => key is null ? 0 : key((T)value).ToByteArray()[15] % partitions;

        services.AddSingleton(new DispatchRoute(typeof(T), typeof(THandler), name, consume, partitions, capacity,
            reuseReadySignal, Partition, Invoke));
    }
}
