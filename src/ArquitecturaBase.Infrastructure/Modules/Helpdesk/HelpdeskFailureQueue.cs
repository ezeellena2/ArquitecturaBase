using System.Diagnostics.CodeAnalysis;
using System.Threading.Channels;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// La cola en memoria de las fallas que anota la app (fase 6, JT64), única por proceso: la escribe
/// <see cref="HelpdeskFailureLoggerProvider"/> sin esperar y la vacía <see cref="HelpdeskFailureBackgroundService"/>. Acotada a
/// <see cref="Capacity"/>: llena, descarta lo nuevo, y quien escribe el log nunca lo nota. Lo que se anota mientras el worker guarda
/// una falla (la base que no contesta, EF Core) no entra: si no, una falla al guardar volvería a la cola sin fin.
/// </summary>
internal sealed class HelpdeskFailureQueue
{
    public const int Capacity = 256;

    private readonly Channel<HelpdeskFailure> channel = Channel.CreateBounded<HelpdeskFailure>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true });

    // Set only in the flow of the worker: an async method that sets it does not pass it back to whoever called it.
    private readonly AsyncLocal<bool> recording = new();

    /// <summary>Deja la falla sin esperar ni lanzar; llena, o desde el worker, no la deja.</summary>
    public void Write(HelpdeskFailure failure)
    {
        if (!recording.Value) channel.Writer.TryWrite(failure);
    }

    public bool TryRead([NotNullWhen(true)] out HelpdeskFailure? failure) => channel.Reader.TryRead(out failure);

    public ValueTask<bool> WaitToReadAsync(CancellationToken cancellationToken) => channel.Reader.WaitToReadAsync(cancellationToken);

    /// <summary>Lo que se anote desde acá en este flujo (y lo que llama) no es una falla nueva: lo llama el worker al guardar.</summary>
    public void IgnoreCurrentFlow() => recording.Value = true;
}
