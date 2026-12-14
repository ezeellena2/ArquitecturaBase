using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>AB-338: the steps of confirming a load that save, one unit of work each under the lock of its contact.</summary>
public interface IWhatsAppConversationalLoadStateService
{
    /// <summary>
    /// Resolves, answers and marks a tap on a load's summary; for «Confirmar» of the latest one it takes the receipt of its revision
    /// instead (step 1 of confirming): true then, and the load is «confirmando» for step 2.
    /// </summary>
    Task<Result<bool>> AttendTapAsync(Guid contactId, WhatsAppAssistantChoiceRow tap, CancellationToken cancellationToken);

    /// <summary>Step 3: saves what the owner answered for the receipt, answers the tap that confirmed and marks it.</summary>
    Task<Result> CompleteAsync(Guid contactId, WhatsAppConversationalLoadOutcome outcome, CancellationToken cancellationToken);
}
