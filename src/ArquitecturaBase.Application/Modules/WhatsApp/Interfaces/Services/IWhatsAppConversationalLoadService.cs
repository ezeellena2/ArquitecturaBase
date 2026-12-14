using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>AB-338: the taps on a load's summary, attended by the round of the contact before what arrived after them.</summary>
public interface IWhatsAppConversationalLoadService
{
    /// <summary>
    /// Rule 4: first repeats the capture of a load being confirmed (after a restart or a failure), then attends the next pending tap on
    /// a load's summary, each step in its own unit of work. True when it attended something, so there may be another (AB-350).
    /// </summary>
    Task<Result<bool>> ProcessTapAsync(Guid contactId, CancellationToken cancellationToken);
}
