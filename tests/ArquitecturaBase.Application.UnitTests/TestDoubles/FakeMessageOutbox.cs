using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;

namespace ArquitecturaBase.Application.UnitTests.TestDoubles;

/// <summary>
/// Junta lo publicado, como el outbox real (ADR 0039), y como él lanza si se publica fuera de la unidad de trabajo dada.
/// No simula el commit: los tests miran lo publicado en el camino que confirma.
/// </summary>
internal sealed class FakeMessageOutbox(FakeUnitOfWork unitOfWork) : IMessageOutbox
{
    public List<object> Published { get; } = [];

    public void Publish<TMessage>(TMessage message)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!unitOfWork.InTransaction)
        {
            throw new InvalidOperationException("A message is published inside a unit of work (ADR 0039).");
        }

        Published.Add(message);
    }

    public List<(object Message, DateTimeOffset At)> Scheduled { get; } = [];

    public void Schedule<TMessage>(TMessage message, DateTimeOffset at)
        where TMessage : class
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!unitOfWork.InTransaction)
        {
            throw new InvalidOperationException("A message is scheduled inside a unit of work (ADR 0039).");
        }

        Scheduled.Add((message, at));
    }
}
