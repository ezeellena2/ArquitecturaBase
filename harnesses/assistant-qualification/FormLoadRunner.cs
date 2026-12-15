using System.Diagnostics;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

namespace AssistantQualification;

// channel-form-load: the turn of a load in course as WhatsApp prepares it. The real dispatch (PrepareAsync) takes the person's message,
// the latest of the conversation, and seals the load's context and the operation; before the ledger and the provider the runner compares
// both with the copy, then submits that operation through the real engine and reads its proposal. It never completes the turn.
internal sealed class FormLoadRunner(IWhatsAppAssistantDispatchService dispatch, IAssistantOperations operations, SafeRunLedger ledger,
    SafeTurnMetadata metadata, QualificationCurrentUser currentUser, TimeProvider clock, QualificationMeasurements measurements)
{
    // Why a case stopped before its ledger and the provider, as a fixed code: the dispatch did not prepare the load's turn as the copy says.
    public string? NotPrepared { get; private set; }

    public async Task<ChannelObservation?> RunAsync(FormLoadCase testCase, FormLoadForm form, FormLoadSeededCase seeded, CancellationToken ct)
    {
        var person = seeded.Account.UserId;
        if (seeded.Account.Culture != testCase.Culture) throw new InvalidOperationException("A form load case goes to an account of its culture.");
        currentUser.Set(person);
        var prepared = await dispatch.PrepareAsync(seeded.Account.ContactId, ct);
        if (prepared.IsFailure || prepared.Value is not { ShouldSubmit: true, RecoverOnly: false, Operation: { } operation } work)
        {
            NotPrepared = "no-load-turn";
            return null;
        }

        if (!QualificationFormLoads.IsAppContext(operation.Context, person, testCase.Culture))
        {
            NotPrepared = "context-differs";
            return null;
        }

        if (operation.RequestId != work.RequestId || !string.Equals(operation.Text, testCase.Message, StringComparison.Ordinal)
            || operation.Attachment is not null || operation.Audio is not null || operation.Document is not null || operation.PreviousRequestId is not null)
        {
            NotPrepared = "operation-differs";
            return null;
        }

        var requestId = operation.RequestId;
        var entry = new QualificationLedgerEntry(testCase.Id, requestId, person, null, null, "before-submit")
        {
            OperationKind = QualificationFormLoads.Operation,
            ChannelId = operation.Context.ChannelId,
            InteractionMode = operation.Context.InteractionMode,
            Culture = operation.Context.Culture,
            SubjectUserId = person,
            ChannelKind = QualificationFormLoads.Kind,
        };
        await ledger.SaveAsync(entry, ct);
        measurements.BeginCase();
        var elapsed = Stopwatch.StartNew();
        var accepted = await operations.SubmitAsync(operation, ct);
        if (accepted.IsFailure) throw QualificationRejections.Stop("form-load-submit", accepted.Error);
        await ledger.SaveAsync(entry with { Phase = "accepted" }, ct);
        var outcome = await ObserveAsync(operation.Context, requestId, ct);
        var technical = await metadata.FindByRequestAsync(person, requestId, ct);
        var turn = new FormLoadTurn(seeded.LoadId, seeded.Revision, testCase.Message,
            QualificationFormLoads.LocalDate(operation.OccurredAtUtc, operation.Context.TimeZoneId), person);
        var checks = new List<CheckEvidence>
        {
            new("bounded-provider-steps", technical.ProviderSteps >= 1 && technical.ProviderSteps <= new AiAssistantLimits().ProviderSteps),
            new("bounded-tool-calls", technical.ToolCalls <= 6),
            new("bounded-tool-bytes", technical.ToolBytes <= 65536 && technical.Capabilities.All(item => item.Bytes <= 16384)),
        };
        checks.AddRange(FormLoadOracle.TurnChecks(testCase, form, turn, outcome, technical));
        return new(requestId, outcome, technical, elapsed.Elapsed.TotalSeconds, checks, measurements.EndCase());
    }

    private async Task<AssistantOperationResponse> ObserveAsync(AssistantChannelContext context, Guid requestId, CancellationToken ct)
    {
        AssistantOperationResponse? outcome = null;
        var deadline = clock.GetUtcNow().AddSeconds(240);
        while (clock.GetUtcNow() < deadline)
        {
            var read = await operations.GetAsync(context, requestId, ct);
            if (read.IsFailure) throw QualificationRejections.Stop("form-load-status", read.Error);
            outcome = read.Value;
            if (outcome.State is not ("pending" or "running" or "queued")) break;
            await Task.Delay(TimeSpan.FromSeconds(2), clock, ct);
        }

        if (outcome is null || outcome.State is "pending" or "running" or "queued")
            throw new TimeoutException("Retain the existing qualification request identity.");
        return outcome;
    }
}
