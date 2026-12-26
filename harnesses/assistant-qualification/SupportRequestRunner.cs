using System.Diagnostics;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;

namespace AssistantQualification;

internal sealed class SupportRequestRunner(
    IAssistantOperations operations,
    IStructuredAttachmentReader attachments,
    IPrivateFileStore files,
    IAiConnectionReader connections,
    SafeRunLedger ledger,
    SafeTurnMetadata metadata,
    QualificationCurrentUser currentUser,
    TimeProvider clock, QualificationUpdates updates,
    QualificationMeasurements measurements)
{
    // What the engine answered last, also when the turn does not end or something fails after it.
    public AssistantOperationResponse? Observed { get; private set; }

    public static QualificationActor ActorFor(SupportRequestCase testCase, QualificationSupportFixture support, QualificationAgentFixture agent) =>
        testCase.ContextKind == "agent" ? agent.Subject(testCase.Culture) : support.Actor(testCase.Culture);

    public async Task<AudioObservation> NormalizeVoiceNoteAsync(SupportRequestCase testCase, QualificationActor actor, CancellationToken ct)
    {
        if (testCase.Audio is not { } audio || !AudioFixtureRules.IsValidVoiceNote(audio) || actor.Culture != testCase.Culture)
            throw new InvalidOperationException("Invalid public support voice note fixture.");
        var bytes = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "audio", audio.FileName), ct);
        if (bytes.LongLength != audio.ByteCount || EvidenceWriter.HashPublicBytes(bytes) != audio.Sha256 || !AudioFixtureRules.IsVoiceNote(bytes))
            throw new InvalidOperationException("Public support voice note fixture changed.");

        var connection = await RequireOpenAiAsync(ct);
        var context = QualificationChannelContexts.CreateAutomaticAudio(actor.UserId, actor.Culture);
        currentUser.Set(actor.UserId);
        var requestId = Guid.CreateVersion7();
        var entry = new QualificationLedgerEntry(testCase.Id + "-audio", requestId, actor.UserId, null, null, "before-submit")
        {
            OperationKind = "audio",
            ChannelId = context.ChannelId,
            InteractionMode = context.InteractionMode,
            Culture = context.Culture,
            SubjectUserId = context.SubjectUserId,
        };
        await ledger.SaveAsync(entry, ct);
        var key = "qualification/audio/" + requestId.ToString("N") + Path.GetExtension(audio.FileName);
        using (var input = new MemoryStream(bytes, writable: false))
            if (!await files.WriteOnceAsync(key, input, audio.ContentType, ct))
                throw new InvalidOperationException("A qualification object already exists; observe its request instead.");

        measurements.BeginCase();
        var elapsed = Stopwatch.StartNew();
        var now = clock.GetUtcNow().UtcDateTime;
        var accepted = await operations.SubmitAsync(new(requestId, context, string.Empty, now, now.AddMinutes(15))
            { Audio = new(key, audio.FileName, audio.ContentType, bytes.LongLength, audio.Sha256, now.AddMinutes(15)) }, ct);
        if (accepted.IsFailure) throw QualificationRejections.Stop("support-audio-submit", accepted.Error);
        await ledger.SaveAsync(entry with { Phase = "accepted" }, ct);
        var result = await ObserveAsync(context, requestId, "support-audio-status", ct);
        var technical = await metadata.FindByRequestAsync(actor.UserId, requestId, ct);
        var current = await connections.FindAsync(ct);
        var same = connection.Provider == current.Provider && connection.Model == current.Model && connection.Revision == current.Revision;
        return new(result, technical, elapsed.Elapsed.TotalSeconds,
            AudioRunner.DictationChecks(audio, result, technical, actor.UserId, same), measurements.EndCase());
    }

    public async Task<DocumentObservation> ReadPhotoAsync(SupportRequestCase testCase, QualificationActor actor, CancellationToken ct)
    {
        if (testCase.Photo is not { } photo || actor.Culture != testCase.Culture)
            throw new InvalidOperationException("Invalid public support photo fixture.");
        var bytes = await QualificationSupportRequests.ReadPhotoAsync(photo, ct);
        var name = QualificationChannelDocuments.ChannelName(photo.FileName, photo.ContentType);
        var prepared = await attachments.PrepareAsync(bytes, name, ct);
        if (prepared is not { Rejection: null, Spreadsheet: null, Document: { Reading: null } document }
            || document.MediaType != photo.ContentType || document.Size != photo.ByteCount || document.Sha256 != photo.Sha256)
        {
            throw new InvalidOperationException("Public support photo fixture was not prepared as expected.");
        }

        var connection = await RequireOpenAiAsync(ct);
        var context = QualificationChannelDocuments.ReadingContext(actor.UserId, actor.Culture);
        currentUser.Set(actor.UserId);
        var requestId = Guid.CreateVersion7();
        var entry = new QualificationLedgerEntry(testCase.Id + "-document", requestId, actor.UserId, null, null, "before-submit")
        {
            OperationKind = QualificationSupportRequests.ReadingOperation,
            ChannelId = context.ChannelId,
            Culture = context.Culture,
            SubjectUserId = actor.UserId,
            InteractionMode = AssistantInteractionMode.Assistant,
        };
        await ledger.SaveAsync(entry, ct);
        var key = QualificationDocuments.Key(requestId, document.MediaType);
        using (var input = new MemoryStream(bytes, writable: false))
            if (!await files.WriteOnceAsync(key, input, document.MediaType, ct))
                throw new InvalidOperationException("A qualification object already exists; observe its request instead.");

        measurements.BeginCase();
        var elapsed = Stopwatch.StartNew();
        var now = clock.GetUtcNow().UtcDateTime;
        var accepted = await operations.SubmitAsync(new(requestId, context, string.Empty, now, now.AddDays(1))
            { Document = QualificationDocuments.Descriptor(key, document, now.AddDays(1)) }, ct);
        if (accepted.IsFailure) throw QualificationRejections.Stop("support-photo-submit", accepted.Error);
        await ledger.SaveAsync(entry with { Phase = "accepted" }, ct);
        var result = await ObserveAsync(context, requestId, "support-photo-status", ct);
        var technical = await metadata.FindByRequestAsync(actor.UserId, requestId, ct);
        var current = await connections.FindAsync(ct);
        var same = connection.Provider == current.Provider && connection.Model == current.Model && connection.Revision == current.Revision;
        return new(result, technical, elapsed.Elapsed.TotalSeconds,
            SupportRequestOracle.PhotoReadingChecks(photo, result, technical, context.ChannelId, same),
            measurements.EndCase(), key, document);
    }

    public async Task<ChannelObservation> RunAsync(
        SupportRequestCase testCase,
        QualificationSupportFixture support,
        QualificationAgentFixture agent,
        QualificationChannelFixture forms,
        CancellationToken ct,
        AudioObservation? dictated = null,
        DocumentObservation? read = null)
    {
        if (!QualificationSupportRequests.IsValid(testCase)
            || (testCase.Audio is null) != (dictated is null)
            || (testCase.Photo is null) != (read is null)
            || (read is not null && (read.Key is null || read.Prepared is null || read.Result.DocumentReading is null)))
        {
            throw new InvalidOperationException("A support case needs its exact normalized audio or read photo.");
        }

        var actor = ActorFor(testCase, support, agent);
        var context = QualificationSupportRequests.Context(actor, testCase.ContextKind, support.ProposeCapability);
        var heard = dictated is null
            ? null
            : dictated.Result is { State: "completed", NormalizedAudio.Text: { Length: > 0 and <= 4000 } transcript }
                ? transcript
                : throw new InvalidOperationException("Support voice note normalization did not complete.");
        var text = QualificationSupportRequests.Text(testCase, heard);
        currentUser.Set(actor.UserId);
        var requestId = Guid.CreateVersion7();
        var entry = new QualificationLedgerEntry(testCase.Id, requestId, actor.UserId, null, null, "before-submit")
        {
            OperationKind = QualificationSupportRequests.Operation,
            ChannelId = context.ChannelId,
            InteractionMode = context.InteractionMode,
            Culture = context.Culture,
            SubjectUserId = actor.UserId,
            ChannelKind = testCase.ContextKind,
        };
        await ledger.SaveAsync(entry, ct);
        var now = clock.GetUtcNow().UtcDateTime;
        AssistantAttachmentInput? attachment = null;
        if (read is not null)
        {
            var name = QualificationChannelDocuments.ChannelName(testCase.Photo!.FileName, testCase.Photo.ContentType);
            attachment = AssistantAttachmentInput.ForDocument(
                read.Key!,
                name,
                now.AddDays(1),
                read.Prepared! with { FileName = name, Reading = read.Result.DocumentReading });
        }

        measurements.BeginCase();
        var elapsed = Stopwatch.StartNew();
        var accepted = await operations.SubmitAsync(new(requestId, context, text, now, now.AddDays(1)) { Attachment = attachment }, ct);
        if (accepted.IsFailure) throw QualificationRejections.Stop("support-submit", accepted.Error);
        await ledger.SaveAsync(entry with { Phase = "accepted" }, ct);
        var outcome = await ObserveAsync(context, requestId, "support-status", ct);
        var technical = await metadata.FindByRequestAsync(actor.UserId, requestId, ct);
        var observed = technical.Capabilities.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        var checks = new List<CheckEvidence>
        {
            new("completed", outcome.State == "completed"),
            new("real-channel-provenance", outcome.Provenance?.ChannelId == context.ChannelId),
            new("no-home-tools", !technical.Capabilities.Any(item => QualificationSeed.HomeCapabilities.Contains(item.Id))),
            new("bounded-provider-steps", technical.ProviderSteps >= 1 && technical.ProviderSteps <= new AiAssistantLimits().ProviderSteps),
            new("bounded-tool-calls", technical.ToolCalls <= 6),
            new("bounded-tool-bytes", technical.ToolBytes <= 65536 && technical.Capabilities.All(item => item.Bytes <= 16384)),
            new("proposal-from-observed-owner", outcome.Proposal is not null && observed.Contains(outcome.Proposal.Capability.Id)),
        };

        if (read is not null)
        {
            checks.Add(new("turn-carried-the-photo", technical.AttachmentKey == read.Key
                && technical.AttachmentSha256 == testCase.Photo!.Sha256
                && technical.AttachmentSize == testCase.Photo.ByteCount));
        }

        if (dictated is not null)
        {
            checks.Add(new("interpreted-server-transcript", testCase.Question.Length == 0 && string.Equals(text, heard, StringComparison.Ordinal)
                && dictated.Result.RequestId != requestId && technical.ConversationId != dictated.Metadata.ConversationId));
        }

        checks.AddRange(SupportRequestOracle.TurnChecks(testCase, context, support.ProposeCapability, outcome, technical, forms));
        return new(requestId, outcome, technical, elapsed.Elapsed.TotalSeconds, checks, measurements.EndCase());
    }

    private async Task<ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models.AiConnectionRow> RequireOpenAiAsync(CancellationToken ct)
    {
        var connection = await connections.FindAsync(ct);
        if (!connection.Enabled || connection.Provider.ToString() != "OpenAI" || connection.Model != "gpt-6.1-sol")
            throw new InvalidOperationException("The existing OpenAI connection is unavailable.");
        return connection;
    }

    private async Task<AssistantOperationResponse> ObserveAsync(AssistantChannelContext context, Guid requestId, string phase, CancellationToken ct)
    {
        AssistantOperationResponse? outcome = null;
        await foreach (var _ in updates.ObserveAsync(context.ActorUserId, requestId, ct))
        {
            var read = await operations.GetAsync(context, requestId, ct);
            if (read.IsFailure) throw QualificationRejections.Stop(phase, read.Error);
            Observed = outcome = read.Value;
            if (outcome.State is not ("pending" or "running" or "queued")) break;
        }

        if (outcome is null || outcome.State is "pending" or "running" or "queued")
            throw new TimeoutException("Retain the existing qualification request identity.");
        return outcome;
    }
}
