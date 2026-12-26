using System.Diagnostics;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;

namespace AssistantQualification;

/// <summary>
/// channel-agent (Casos del asistente): one message of a person to the business with a saved agent, in the person's own automatic
/// conversation. The app's dispatch (PrepareAsync) takes the message and seals the context and the operation, with what this person's
/// permissions and the agent's Límites give; before the ledger and the provider the runner compares that context with the copy its evidence
/// names. The engine preloads the agent, the form candidates and the history and closes on up to three proposals; the harness reads them
/// back by Get and checks finite facts in memory, never the text it exports. It never completes the turn.
/// </summary>
internal sealed class AgentRunner(IWhatsAppAssistantDispatchService dispatch, IAssistantOperations operations, SafeRunLedger ledger, SafeTurnMetadata metadata,
    QualificationCurrentUser currentUser, QualificationUpdates updates, QualificationMeasurements measurements)
{
    // Why a case stopped before its ledger and the provider, as a fixed code: the app did not prepare the turn as the copy says.
    public string? NotPrepared { get; private set; }

    // What the engine answered last, also when the turn does not end or something fails after it.
    public AssistantOperationResponse? Observed { get; private set; }

    /// <summary>The operation the app would send to the engine for this message, or null with the reason in <see cref="NotPrepared"/>.</summary>
    public async Task<AssistantOperationRequest?> PrepareAsync(AgentCase testCase, AgentSeededCase seeded, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(testCase);
        ArgumentNullException.ThrowIfNull(seeded);
        currentUser.Set(seeded.Person.UserId);
        var prepared = await dispatch.PrepareAsync(seeded.ContactId, ct);
        if (prepared.IsFailure || prepared.Value is not { ShouldSubmit: true, RecoverOnly: false, Operation: { } operation } work)
        {
            NotPrepared = "no-agent-turn";
            return null;
        }

        if (!QualificationAgentTurns.IsAppContext(operation.Context, seeded.Person, seeded.ChannelKind))
        {
            NotPrepared = "context-differs";
            return null;
        }

        if (operation.RequestId != work.RequestId || !string.Equals(operation.Text, testCase.Question, StringComparison.Ordinal)
            || operation.Attachment is null != testCase.Spreadsheet is null || operation.Audio is not null || operation.Document is not null
            || operation.PreviousRequestId is not null)
        {
            NotPrepared = "operation-differs";
            return null;
        }

        return operation;
    }

    public async Task<ChannelObservation?> RunAsync(AgentCase testCase, AgentSeededCase seeded, QualificationChannelFixture forms, CancellationToken ct)
    {
        if (await PrepareAsync(testCase, seeded, ct) is not { } operation) return null;
        var person = seeded.Person.UserId;
        var context = operation.Context;
        var requestId = operation.RequestId;
        QualificationLedgerEntry Entry(string phase) => new(testCase.Id, requestId, person, null, null, phase)
        {
            OperationKind = "channel", ChannelId = context.ChannelId, InteractionMode = context.InteractionMode, Culture = context.Culture,
            SubjectUserId = person, ChannelKind = seeded.ChannelKind,
        };
        await ledger.SaveAsync(Entry("before-submit"), ct);
        measurements.BeginCase();
        var elapsed = Stopwatch.StartNew();
        var accepted = await operations.SubmitAsync(operation, ct);
        if (accepted.IsFailure) throw QualificationRejections.Stop("agent-submit", accepted.Error);
        await ledger.SaveAsync(Entry("accepted"), ct);
        AssistantOperationResponse? outcome = null;
        await foreach (var _ in updates.ObserveAsync(context.ActorUserId, requestId, ct))
        {
            var read = await operations.GetAsync(context, requestId, ct);
            if (read.IsFailure) throw QualificationRejections.Stop("agent-status", read.Error);
            Observed = outcome = read.Value;
            if (outcome.State is not ("pending" or "running" or "queued")) break;
        }
        if (outcome is null || outcome.State is "pending" or "running" or "queued") throw new TimeoutException("Retain the existing qualification request identity.");
        var technical = await metadata.FindByRequestAsync(person, requestId, ct);
        var observed = technical.Capabilities.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        // The engine leaves a data question out of the steps and calls of a turn: it explores the source as long as its time and bytes last.
        var data = testCase.Actions.Any(action => action.Kind == "data");
        var checks = new List<CheckEvidence>
        {
            new("completed", outcome.State == "completed"),
            new("real-channel-provenance", outcome.Provenance?.ChannelId == context.ChannelId),
            new("required-tools-observed", testCase.RequiredTools.All(observed.Contains)),
            new("no-home-tools", !technical.Capabilities.Any(item => QualificationSeed.HomeCapabilities.Contains(item.Id))),
            new("bounded-provider-steps", technical.ProviderSteps >= 1 && (data || technical.ProviderSteps <= new AiAssistantLimits().ProviderSteps)),
            new("bounded-tool-calls", data || technical.ToolCalls <= 6),
            new("bounded-tool-bytes", technical.ToolBytes <= 65536 && technical.Capabilities.All(item => item.Bytes <= 16384)),
        };
        checks.AddRange(AgentOracle.ContextChecks(technical, context, person));
        checks.AddRange(AgentOracle.Checks(testCase, new(outcome.Proposal, outcome.Proposals, technical.Capabilities, operation.OccurredAtUtc)
            { PersonalAnswer = outcome.PersonalAnswer?.Text }, forms, person));
        return new(requestId, outcome, technical, elapsed.Elapsed.TotalSeconds, checks, measurements.EndCase());
    }
}
