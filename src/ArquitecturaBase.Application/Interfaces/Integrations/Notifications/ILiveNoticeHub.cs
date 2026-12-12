using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Integrations.Notifications;

public interface ILiveNoticeHub
{
    /// <summary>
    /// Si la cuenta tendría lugar para un stream más, mirado en memoria y con la misma regla que <see cref="TryOpen"/> (M14):
    /// quien abre lo pregunta antes de leer la cuenta y sus permisos, así un intento rechazado no consulta la base.
    /// </summary>
    Result CheckCapacity(Guid userId);

    /// <summary>
    /// Abre el stream. Con <paramref name="resumeFrom"/> de esta misma época, si todavía recuerda lo que la pestaña no leyó,
    /// se lo manda primero y el <c>ready</c> dice que reanudó (M14).
    /// </summary>
    Result<LiveNoticeStreamResponse> TryOpen(
        Guid userId,
        IReadOnlySet<string> effectivePermissions,
        DateTimeOffset? sessionExpiresAtUtc,
        LiveNoticeResumePoint? resumeFrom = null);
}
