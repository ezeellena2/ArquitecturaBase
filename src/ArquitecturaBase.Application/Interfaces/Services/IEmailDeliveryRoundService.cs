using ArquitecturaBase.Application.Models.Emails;

namespace ArquitecturaBase.Application.Interfaces.Services;

/// <summary>
/// ADR 0039 (MW3): corre una vuelta de la cola de correo y dice cuándo hace falta otra: <c>null</c> si no queda nada o el host se
/// apaga, cero si queda otro listo o ya esperó un tramo corto en memoria, o el plazo que el handler programa.
/// </summary>
public interface IEmailDeliveryRoundService
{
    const string Channel = "email";

    static readonly IReadOnlyCollection<string> MessageTypes = [nameof(EmailMessage)];

    Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken);
}
