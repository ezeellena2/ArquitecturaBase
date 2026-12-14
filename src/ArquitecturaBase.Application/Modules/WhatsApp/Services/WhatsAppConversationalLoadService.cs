using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// AB-338, rule 4: confirming a load is a step coordinator (ADR 0001, amendment of 2026-12-06), like a Flow's reply. It never saves:
/// <list type="number">
/// <item>the state service checks access, link, time and files, and takes the receipt of the revision («confirmando»);</item>
/// <item>Formularios captures with that receipt through the neutral port, outside any unit of work, and checks permission and version
/// again in its own;</item>
/// <item>the state service saves the number, or takes the load back in course with the reason.</item>
/// </list>
/// A load found «confirmando» (a restart or a failure between the steps) repeats step 2 with the same receipt before anything else, and
/// the owner answers the same. Taps are attended one at a time in the order of <c>InboundSequence</c>, before what arrived after them,
/// by the round of the contact (AB-350).
/// </summary>
internal sealed class WhatsAppConversationalLoadService(IWhatsAppAssistantReader reader, IWhatsAppConversationalLoadReader loads,
    IWhatsAppConversationalLoadStateService state, IStructuredRecordSink records, WhatsAppConversationalLoadFilePolicy files,
    ILogger<WhatsAppConversationalLoadService> logger) : IWhatsAppConversationalLoadService
{
    /// <summary>The owner's refusal of a version no longer conversed (the plan's rule 5 and CC-D10 name it): another may be conversed now.</summary>
    internal const string ConversationUnavailableCode = "Forms.Record.ConversationUnavailable";

    public Task<Result<bool>> ProcessTapAsync(Guid contactId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<bool>>(logger, "ProcessWhatsAppConversationalLoadTap", async () =>
        {
            if (await loads.FindConfirmingAsync(contactId, cancellationToken) is { } confirming)
            {
                var resumed = await CaptureAsync(confirming, cancellationToken);
                return resumed.IsFailure ? resumed.Error : Result.Success(true);
            }
            var tap = await reader.FindPendingConversationalLoadTapAsync(contactId, cancellationToken);
            if (tap is null) return Result.Success(false);
            var attended = await state.AttendTapAsync(contactId, tap, cancellationToken);
            if (attended.IsFailure) return attended.Error;
            if (attended.Value && await loads.FindConfirmingAsync(contactId, cancellationToken) is { } capture)
            {
                var completed = await CaptureAsync(capture, cancellationToken);
                if (completed.IsFailure) return completed.Error;
            }
            return Result.Success(true);
        });

    // Steps 2 and 3. The copies are read and the owner captures between the two units of work; what comes back is saved by step 3.
    private async Task<Result> CaptureAsync(WhatsAppConversationalLoadCaptureRow load, CancellationToken cancellationToken)
    {
        var (inputs, missing) = await files.OpenAsync(load.ContactId, load.Files, cancellationToken);
        if (missing.Count > 0)
            return await state.CompleteAsync(load.ContactId, new(load.LoadId, load.ReceiptId, null, missing, null), cancellationToken);
        var request = new StructuredRecordCaptureRequest(load.ReceiptId, load.DefinitionId, load.VersionId, load.ActorUserId, load.SubmittedAtUtc,
            load.Values, null, inputs) { PresentationCulture = load.Culture };
        var capture = await records.CaptureConversationAsync(request, cancellationToken);
        // CC-D10: the version is no longer conversed; the owner says which one is now, with what of the load follows in it.
        var move = capture.State != "Completed" && capture.ErrorCode == ConversationUnavailableCode
            ? await records.FindConversationMoveAsync(load.DefinitionId, load.VersionId, load.Values,
                [.. load.Files.Select(file => file.FieldId).Distinct()], cancellationToken)
            : null;
        return await state.CompleteAsync(load.ContactId, new(load.LoadId, load.ReceiptId, capture, [], move), cancellationToken);
    }
}
