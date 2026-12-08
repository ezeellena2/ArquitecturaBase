namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// La cola del envío de Soporte (<c>Helpdesk:Worker</c>), con el nombre de opciones de las demás (<c>ArcaVoucherWorkerOptions</c>).
/// Sólo existe para los tests, que apagan el procesamiento en segundo plano de Wolverine y corren las rondas cuando quieren.
/// </summary>
internal sealed class HelpdeskDispatchWorkerOptions
{
    public const string SectionName = "Helpdesk:Worker";

    public bool ProcessInBackground { get; init; } = true;
}
