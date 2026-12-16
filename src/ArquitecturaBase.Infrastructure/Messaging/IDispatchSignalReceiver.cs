namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>Avisos de cambios ya confirmados. La recuperación vuelve a validar sólo las operaciones en curso.</summary>
internal interface IDispatchSignalReceiver
{
    void Receive(string payload);
    void Resync();
}
