using System.Data.Common;
using ArquitecturaBase.Infrastructure.Persistence;
using Wolverine;
using Wolverine.RDBMS;
using Wolverine.Runtime;
using IMessageOutbox = ArquitecturaBase.Application.Interfaces.Integrations.Messaging.IMessageOutbox;

namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// El outbox de Wolverine dentro de la unidad de trabajo (ADR 0039). Lo publicado se junta en memoria; <see cref="UnitOfWork"/>
/// lo guarda en su transacción justo antes del commit, lo libera a su cola después y lo descarta si no confirma.
/// Cada unidad de trabajo usa un contexto de Wolverine nuevo: uno libera una sola vez (<c>MultiFlushMode.OnlyOnce</c>), y
/// un scope puede abrir varias. Guardar al final deja los envelopes fuera de los savepoints de Identity. Es scoped, como el
/// contexto y la unidad de trabajo.
/// </summary>
internal sealed class MessageOutbox(ApplicationDbContext dbContext, IWolverineRuntime runtime) : IMessageOutbox
{
    // Lo que espera su hora la lleva; lo demás sale al liberar.
    private readonly List<(object Message, DateTimeOffset? At)> _published = [];
    private MessageContext? _saved;

    public void Publish<TMessage>(TMessage message)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);

        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A message is published inside a unit of work (ADR 0039).");
        }

        _published.Add((message, null));
    }

    public void Schedule<TMessage>(TMessage message, DateTimeOffset at)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);

        if (dbContext.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A message is scheduled inside a unit of work (ADR 0039).");
        }

        _published.Add((message, at));
    }

    /// <summary>Antes de confirmar: lo publicado se guarda en la misma transacción que el caso de uso.</summary>
    internal async Task SaveAsync(DbTransaction transaction)
    {
        if (_published.Count == 0)
        {
            return;
        }

        var messages = new MessageContext(runtime);
        await messages.EnlistInOutboxAsync(new DatabaseEnvelopeTransaction((IMessageDatabase)runtime.Storage, transaction));
        foreach (var (message, at) in _published)
        {
            if (at is { } time)
            {
                await messages.ScheduleAsync(message, time);
            }
            else
            {
                await messages.PublishAsync(message);
            }
        }

        _published.Clear();
        _saved = messages;
    }

    /// <summary>
    /// Después de confirmar: lo guardado pasa a su cola en el acto. Si la app se cae antes, Wolverine lo retoma al arrancar;
    /// si falla el paso a la cola, lo anota en su log y la fila queda para el próximo arranque.
    /// </summary>
    internal async Task ReleaseAsync()
    {
        var saved = _saved;
        _saved = null;

        if (saved is not null)
        {
            await saved.FlushOutgoingMessagesAsync();
        }
    }

    /// <summary>Si no confirma: lo publicado no sale. Lo que llegó a guardarse se deshace con la transacción.</summary>
    internal void Discard()
    {
        _published.Clear();
        _saved = null;
    }
}
