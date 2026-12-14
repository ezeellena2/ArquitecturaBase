using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

/// <summary>AB-338: the steps of confirming a load that save, one unit of work each under the lock of its contact.</summary>
public interface IWhatsAppConversationalLoadStateService
{
    /// <summary>
    /// Resolves, answers and marks a tap on a load's summary; for «Confirmar» of the latest one it takes the receipt of its revision
    /// instead (step 1 of confirming); while its load is being confirmed it leaves the tap alone.
    /// </summary>
    Task<Result<WhatsAppConversationalLoadTapResponse>> AttendTapAsync(Guid contactId, WhatsAppAssistantChoiceRow tap, CancellationToken cancellationToken);

    /// <summary>Step 3: saves what the owner answered for the receipt, answers the tap that confirmed and marks it.</summary>
    Task<Result> CompleteAsync(Guid contactId, WhatsAppConversationalLoadOutcome outcome, CancellationToken cancellationToken);

    /// <summary>
    /// A failure between the steps, counted like the acquisition of a file; true when the confirmation gives up: the load pauses and a
    /// person takes the conversation.
    /// </summary>
    Task<Result<bool>> RegisterFailureAsync(Guid contactId, Guid loadId, Guid receiptId, CancellationToken cancellationToken);
}
