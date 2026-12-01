namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// El worker del envío, <see cref="HelpdeskDispatchBackgroundService"/> (<c>Helpdesk:Worker</c>), con el nombre de opciones
/// de los demás (<c>ArcaVoucherWorkerOptions</c>). Sólo existe para los tests, que lo apagan y corren las vueltas cuando
/// quieren, como el de la cola de ARCA; la espera entre revisiones es técnica y va en el código.
/// </summary>
internal sealed class HelpdeskDispatchWorkerOptions
{
    public const string SectionName = "Helpdesk:Worker";

    public bool ProcessInBackground { get; init; } = true;
}
