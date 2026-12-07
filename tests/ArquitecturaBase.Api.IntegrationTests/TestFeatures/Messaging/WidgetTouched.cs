using System.Collections.Concurrent;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;

/// <summary>Mensaje de prueba del ADR 0039: lleva sólo el id del widget.</summary>
public sealed record WidgetTouched(Guid WidgetId);

/// <summary>Handler de prueba: anota cada widget que procesó en la sonda.</summary>
public sealed class WidgetTouchedHandler(WidgetTouchedProbe probe)
{
    public void Handle(WidgetTouched message)
    {
        ArgumentNullException.ThrowIfNull(message);
        probe.Record(message.WidgetId);
    }
}

/// <summary>Lo que procesó el handler de prueba, para esperarlo desde un test.</summary>
public sealed class WidgetTouchedProbe
{
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource> _handled = new();

    public void Record(Guid widgetId) =>
        _handled.GetOrAdd(widgetId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();

    public bool Handled(Guid widgetId) => _handled.TryGetValue(widgetId, out var handled) && handled.Task.IsCompleted;

    public async Task<bool> WaitAsync(Guid widgetId, TimeSpan patience, CancellationToken cancellationToken)
    {
        var handled = _handled.GetOrAdd(widgetId, _ => new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        try
        {
            await handled.Task.WaitAsync(patience, cancellationToken);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }
}
