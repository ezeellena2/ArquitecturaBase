using System.Diagnostics;
using System.Globalization;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using Microsoft.Extensions.DependencyInjection;

namespace AssistantQualification;

internal sealed record HelpdeskClassificationObservation(AssistantOperationResponse Result, TurnMetadata Metadata, double ElapsedSeconds,
    IReadOnlyList<CheckEvidence> Checks, MeasurementSnapshot Measurements);

// helpdesk-classification: each request goes through the app as the dispatch worker takes it, each step in its own scope. The real alta
// saves it, the dispatch reserves it and the real step saves «pedida» with the case's options and builds the operation with the app's
// internal policy; only the Jira read is left out, because the options come from the fixture. The harness submits that operation and
// observes it itself, without the ticket's one-minute wait, and the worker's next step saves what the AI proposed. No ticket is created:
// the module's Jira is fictitious and nothing sends to it.
internal static class HelpdeskClassificationRunner
{
    // Fictitious W3C trace id: the request saves it as its last error, which the text for the AI leaves out with the name and the mail.
    private const string LastTraceId = "00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01";
    private const string RequesterName = "Helpdesk requester";
    private const string MailDomain = "@example.invalid";

    public static async Task<IReadOnlyList<QualificationActor>> SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        await using var scope = services.CreateAsyncScope();
        var provider = scope.ServiceProvider;
        var users = provider.GetRequiredService<IUserRepository>();
        var roles = provider.GetRequiredService<IRoleRepository>();
        var requesters = new List<QualificationActor>();
        var seeded = await provider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
        {
            await roles.CreateAsync(HelpdeskClassificationCases.RequesterRoleName, "Fictitious helpdesk classification qualification role",
                [HelpdeskPermissions.Request], token);
            for (var index = 1; index <= HelpdeskClassificationCases.Requesters; index++)
            {
                var suffix = index.ToString("00", CultureInfo.InvariantCulture);
                var person = await users.CreateAsync(
                    Email.Create("helpdesk-requester-" + suffix + MailDomain).Value,
                    PhoneNumber.Create("+54935155507" + suffix).Value,
                    true,
                    RequesterName + " " + suffix,
                    HelpdeskClassificationCases.Culture,
                    token);
                await users.SetRolesAsync(person.Id, [HelpdeskClassificationCases.RequesterRoleName], token);
                requesters.Add(new(person.Id, "helpdesk-requester-" + suffix, HelpdeskClassificationCases.Culture, HelpdeskClassificationCases.RequesterRoleName));
            }

            return Result.Success();
        }, CommitPolicy.OnSuccess, ct);
        if (seeded.IsFailure) throw new InvalidOperationException("Qualification helpdesk seed failed.");
        return requesters;
    }

    public static async Task<HelpdeskClassificationObservation> RunAsync(IServiceProvider services, HelpdeskClassificationCase testCase,
        QualificationActor requester, CancellationToken ct)
    {
        if (!HelpdeskClassificationCases.IsValid(testCase)) throw new InvalidOperationException("Invalid public helpdesk classification case.");

        // The alta, in the requester's session: the real validation, without captures. Its five-second wait finds the request still
        // «Enviando», because this host's dispatch worker does not run in the background.
        Guid requestId;
        await using (var scope = services.CreateAsyncScope())
        {
            var provider = scope.ServiceProvider;
            var connection = await provider.GetRequiredService<IAiConnectionReader>().FindAsync(ct);
            if (!connection.Enabled || connection.Provider.ToString() != "OpenAI" || connection.Model != "gpt-6.1-sol"
                || (await provider.GetRequiredService<IAssistantOperations>().GetAvailabilityAsync(ct)).State != "available")
            {
                throw new InvalidOperationException("The existing OpenAI connection is unavailable.");
            }

            provider.GetRequiredService<QualificationCurrentUser>().Set(requester.UserId);
            var created = await provider.GetRequiredService<IHelpdeskRequestService>().CreateAsync(new CreateHelpdeskRequestRequest(
                testCase.Type, testCase.Title, testCase.Description, testCase.ScreenName, testCase.ScreenPath, LastTraceId, []), ct);
            if (created.IsFailure) throw QualificationRejections.Stop("helpdesk-request-create", created.Error);
            requestId = created.Value.Id;
        }

        HelpdeskDispatchWorkResponse work;
        await using (var scope = services.CreateAsyncScope())
        {
            work = await scope.ServiceProvider.GetRequiredService<IHelpdeskDispatchService>().ReserveAsync(requestId, ct)
                ?? throw new InvalidOperationException("The fictitious helpdesk request was not reserved.");
        }

        AssistantOperationRequest operation;
        await using (var scope = services.CreateAsyncScope())
        {
            var requested = await scope.ServiceProvider.GetRequiredService<IHelpdeskClassificationSteps>()
                .RequestAsync(work, new HelpdeskClassificationOptions(testCase.Components, testCase.Priorities), ct);
            if (requested.IsFailure) throw QualificationRejections.Stop("helpdesk-classification-request", requested.Error);
            operation = requested.Value.Operation ?? throw Differs("operation-built");
        }

        // Before the ledger and the provider: the operation is the one this copy resumes, with the whole request and without the person.
        foreach (var check in HelpdeskClassificationOracle.RequestChecks(testCase, operation, requester.UserId, requestId,
                     [LastTraceId, RequesterName, MailDomain]))
        {
            if (!check.Passed) throw Differs(check.Id);
        }

        var measurements = services.GetRequiredService<QualificationMeasurements>();
        var entry = new QualificationLedgerEntry(testCase.Id, operation.RequestId, requester.UserId, requestId, null, "before-submit")
        {
            OperationKind = HelpdeskClassificationCases.Operation,
            ChannelId = operation.Context.ChannelId,
            Culture = operation.Context.Culture,
        };
        AssistantOperationResponse outcome;
        TurnMetadata technical;
        double seconds;
        MeasurementSnapshot measured;
        await using (var scope = services.CreateAsyncScope())
        {
            var provider = scope.ServiceProvider;
            var ledger = provider.GetRequiredService<SafeRunLedger>();
            await ledger.SaveAsync(entry, ct);
            provider.GetRequiredService<QualificationCurrentUser>().Set(requester.UserId);
            var operations = provider.GetRequiredService<IAssistantOperations>();
            measurements.BeginCase();
            var elapsed = Stopwatch.StartNew();
            var accepted = await operations.SubmitAsync(operation, ct);
            if (accepted.IsFailure) throw QualificationRejections.Stop("helpdesk-classification-submit", accepted.Error);
            await ledger.SaveAsync(entry with { Phase = "accepted" }, ct);
            outcome = await ObserveAsync(operations, operation, provider.GetRequiredService<TimeProvider>(), ct);
            seconds = elapsed.Elapsed.TotalSeconds;
            measured = measurements.EndCase();
            technical = await provider.GetRequiredService<SafeTurnMetadata>().FindByRequestAsync(requester.UserId, operation.RequestId, ct);
        }

        // What the worker does next with a completed operation: the request saves the proposal for its ticket, or refuses it.
        var proposal = HelpdeskClassificationOracle.ProposalOf(outcome);
        HelpdeskTicketClassification? saved = null;
        if (proposal is not null)
        {
            await using var scope = services.CreateAsyncScope();
            var classified = await scope.ServiceProvider.GetRequiredService<IHelpdeskClassificationSteps>().ClassifyAsync(work, proposal, ct);
            saved = classified.IsSuccess ? classified.Value.Classification : null;
        }

        IReadOnlyList<CheckEvidence> checks = [.. HelpdeskClassificationOracle.TurnChecks(testCase, outcome, technical),
            HelpdeskClassificationOracle.TicketCheck(proposal, saved)];
        return new(outcome, technical, seconds, checks, measured);
    }

    // The operation's content expires with the ticket's wait: one that outlives it ends expired, as in the app.
    private static async Task<AssistantOperationResponse> ObserveAsync(IAssistantOperations operations, AssistantOperationRequest operation,
        TimeProvider clock, CancellationToken ct)
    {
        AssistantOperationResponse? outcome = null;
        var deadline = clock.GetUtcNow().AddSeconds(240);
        while (clock.GetUtcNow() < deadline)
        {
            var read = await operations.GetAsync(operation.Context, operation.RequestId, ct);
            if (read.IsFailure) throw QualificationRejections.Stop("helpdesk-classification-status", read.Error);
            outcome = read.Value;
            if (outcome.State is not ("pending" or "running" or "queued")) break;
            await Task.Delay(TimeSpan.FromSeconds(2), clock, ct);
        }

        return outcome is null || outcome.State is "pending" or "running" or "queued"
            ? throw new TimeoutException("Retain the existing qualification request identity.")
            : outcome;
    }

    // Only the fixed id of the check that differs is printed, never the request, the options or the text.
    private static InvalidOperationException Differs(string check)
    {
        Console.Error.WriteLine("qualification-helpdesk-classification-request-differs: " + check);
        return new InvalidOperationException("The helpdesk classification request differs from its case.");
    }
}
