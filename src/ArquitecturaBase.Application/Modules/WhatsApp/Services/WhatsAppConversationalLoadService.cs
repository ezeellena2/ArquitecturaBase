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
/// <item>the state service checks access, link, time and files, takes the receipt of the revision («confirmando») and seals the files
/// as their capture sends them;</item>
/// <item>Formularios captures with that receipt through the neutral port, outside any unit of work, and checks permission and version
/// again in its own;</item>
/// <item>the state service saves the number, or takes the load back in course with the reason.</item>
/// </list>
/// A load found «confirmando» (a restart or a failure between the steps) repeats step 2 with the same receipt and the same sealed files
/// before anything else, and the owner answers what the receipt kept, without reading any file. A failure is counted, and the
/// confirmation gives up as a file that cannot be acquired. Taps are attended one at a time in the order of <c>InboundSequence</c>,
/// before what arrived after them, by the round of the contact (AB-350).
/// </summary>
internal sealed class WhatsAppConversationalLoadService(IWhatsAppAssistantReader reader, IWhatsAppConversationalLoadReader loads,
    IWhatsAppConversationalLoadStateService state, IStructuredRecordSink records, WhatsAppConversationalLoadFilePolicy files,
    WhatsAppConversationalLoadReadingPolicy readings, ILogger<WhatsAppConversationalLoadService> logger) : IWhatsAppConversationalLoadService
{
    /// <summary>The owner's refusal of a version no longer conversed (the plan's rule 5 and CC-D10 name it): another may be conversed now.</summary>
    internal const string ConversationUnavailableCode = "Forms.Record.ConversationUnavailable";

    public Task<Result<bool>> ProcessTapAsync(Guid contactId, CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<bool>>(logger, "ProcessWhatsAppConversationalLoadTap", async () =>
        {
            if (await loads.FindConfirmingAsync(contactId, cancellationToken) is { } confirming) return await ConfirmAsync(confirming, cancellationToken);
            var tap = await reader.FindPendingConversationalLoadTapAsync(contactId, cancellationToken);
            if (tap is null) return Result.Success(false);
            var attended = await state.AttendTapAsync(contactId, tap, cancellationToken);
            if (attended.IsFailure) return attended.Error;
            return attended.Value switch
            {
                WhatsAppConversationalLoadTapResponse.Confirming when await loads.FindConfirmingAsync(contactId, cancellationToken) is { } capture =>
                    await ConfirmAsync(capture, cancellationToken),
                // The round that is confirming its load answers it.
                WhatsAppConversationalLoadTapResponse.InFlight => Result.Success(false),
                _ => Result.Success(true),
            };
        });

    // Steps 2 and 3, and a failure between them counted. Until the confirmation gives up, the failure stops the round: nothing after the
    // tap is attended before the owner answers.
    private async Task<Result<bool>> ConfirmAsync(WhatsAppConversationalLoadCaptureRow load, CancellationToken cancellationToken)
    {
        try
        {
            var completed = await CaptureAsync(load, cancellationToken);
            return completed.IsFailure ? completed.Error : Result.Success(true);
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            var gaveUp = await state.RegisterFailureAsync(load.ContactId, load.LoadId, load.ReceiptId, cancellationToken);
            if (gaveUp is { IsSuccess: true, Value: true }) return Result.Success(true);
            throw;
        }
    }

    // The copies are read and the owner captures between the two units of work; what comes back is saved by step 3.
    private async Task<Result> CaptureAsync(WhatsAppConversationalLoadCaptureRow load, CancellationToken cancellationToken)
    {
        var request = new StructuredRecordCaptureRequest(load.ReceiptId, load.DefinitionId, load.VersionId, load.ActorUserId, load.SubmittedAtUtc,
            load.Values, null, await files.OpenAsync(load.Files, cancellationToken)) { PresentationCulture = load.Culture };
        var capture = await records.CaptureConversationAsync(request, cancellationToken);
        // CC-D10: the version is no longer conversed; the owner says which one is now, with what of the load follows in it.
        var move = capture.State != "Completed" && capture.ErrorCode == ConversationUnavailableCode
            ? await records.FindConversationMoveAsync(load.DefinitionId, load.VersionId, load.Values,
                [.. load.Files.Select(file => file.FieldId).Distinct()], cancellationToken)
            : null;
        // And what Formularios makes of the load in it, so the answer asks what is new or shows the summary again.
        var movedRow = move is null || await loads.FindActiveAsync(load.ContactId, cancellationToken) is not { } active || active.LoadId != load.LoadId ? null
            : active with
            {
                VersionId = move.VersionId, Values = move.Answers,
                Files = [.. active.Files.Where(file => move.FileTypes.ContainsKey(file.FieldId))
                    .Select(file => file with { Type = move.FileTypes[file.FieldId] })],
                FillDefaultFieldIds = move.NewFieldIds,
            };
        var moved = movedRow is null ? null : await readings.ProposeAsync(movedRow, [], cancellationToken);
        var described = movedRow is null || moved is null || movedRow.Files.Count == 0 ? null
            : await readings.DescribeAsync(movedRow, null, cancellationToken);
        return await state.CompleteAsync(load.ContactId, new(load.LoadId, load.ReceiptId, capture, move) { Moved = moved, Described = described }, cancellationToken);
    }
}
