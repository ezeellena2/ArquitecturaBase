using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// La clasificación con IA del envío de punta a punta (fase 5), con hosts de la Api sobre la misma base, un
/// <see cref="SimulatedJira"/> con componentes y prioridades y un <see cref="SimulatedAssistant"/> compartidos: el ticket espera
/// a la IA y sale con el componente y la prioridad que eligió, también si el worker la mira tarde mientras dura su contenido; sin
/// IA sale enseguida y sin clasificar; si la IA falla, o no contesta en el minuto (y se cancela), sale sin clasificar; si la
/// clasificación lanza, el intento cuenta como fallido y suelta la reserva; si Jira rechaza los campos, sale sin ellos con un solo
/// ticket; y dos hosts sobre el mismo pedido piden una sola operación y dejan un solo ticket. El reloj es el de la factory: los tests lo mueven
/// para cada vuelta del worker. Cada test borra lo suyo.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskClassificationDispatchTests(ApiFactory factory)
{
    private const string Reason = "Falla al guardar un formulario.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_waits_for_the_assistant_and_its_ticket_carries_the_chosen_component_and_priority()
    {
        var (jira, component, priority) = NewJira();
        var assistant = new SimulatedAssistant(factory.Clock);
        await using var host = Host(jira, assistant);
        var requestId = await AddAsync();
        try
        {
            await Worker(host).ProcessDueAsync(Ct);

            var operation = Assert.Single(assistant.SubmissionsFor(requestId));
            Assert.Empty(jira.IssuesLabeled(RequestLabel(requestId)));
            var waiting = await SavedAsync(requestId);
            Assert.Equal((HelpdeskClassificationState.Requested, (Guid?)operation.RequestId, 0, HelpdeskRequestState.Sending, (Guid?)null),
                (waiting.ClassificationState, waiting.ClassificationOperationId, waiting.Attempts, waiting.State, waiting.LeaseOwner));
            Assert.Equal(HelpdeskClassificationRequestPolicy.ChannelId, operation.Context.ChannelId);

            assistant.Complete(operation.RequestId, new(component, "Formularios"), new(priority, "Alta"), Reason);
            factory.Clock.Advance(HelpdeskRequest.ClassificationRecheckDelay);
            await Worker(host).ProcessDueAsync(Ct);

            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId)));
            Assert.Equal([component], ticket.ComponentIds);
            Assert.Equal(priority, ticket.PriorityId);
            Assert.Contains($"Clasificación: De la IA: Formularios · Alta. {Reason}", ticket.Description, StringComparison.Ordinal);
            var sent = await SavedAsync(requestId);
            Assert.Equal((HelpdeskRequestState.Received, HelpdeskClassificationState.Classified, ticket.Key, 0),
                (sent.State, sent.ClassificationState, sent.TicketKey, sent.Attempts));
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task Without_the_assistant_the_ticket_goes_out_at_once_unclassified()
    {
        var (jira, _, _) = NewJira();
        var assistant = new SimulatedAssistant(factory.Clock) { Availability = "notConfigured" };
        await using var host = Host(jira, assistant);
        var requestId = await AddAsync();
        try
        {
            await Worker(host).ProcessDueAsync(Ct);

            AssertUnclassified(Assert.Single(jira.IssuesLabeled(RequestLabel(requestId))), "la IA de la app no está disponible.");
            Assert.Empty(assistant.SubmissionsFor(requestId));
            await AssertSentUnclassifiedAsync(requestId, HelpdeskUnclassifiedReason.NoAssistant);
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task When_the_assistant_fails_the_ticket_goes_out_unclassified()
    {
        var (jira, _, _) = NewJira();
        var assistant = new SimulatedAssistant(factory.Clock);
        await using var host = Host(jira, assistant);
        var requestId = await AddAsync();
        try
        {
            await Worker(host).ProcessDueAsync(Ct);
            assistant.Fail(Assert.Single(assistant.SubmissionsFor(requestId)).RequestId);
            factory.Clock.Advance(HelpdeskRequest.ClassificationRecheckDelay);
            await Worker(host).ProcessDueAsync(Ct);

            AssertUnclassified(Assert.Single(jira.IssuesLabeled(RequestLabel(requestId))), "la IA no pudo clasificarlo.");
            await AssertSentUnclassifiedAsync(requestId, HelpdeskUnclassifiedReason.AssistantFailed);
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task When_the_assistant_does_not_answer_in_the_minute_the_operation_is_canceled_and_the_ticket_goes_out_unclassified()
    {
        var (jira, _, _) = NewJira();
        var assistant = new SimulatedAssistant(factory.Clock);
        await using var host = Host(jira, assistant);
        var requestId = await AddAsync();
        try
        {
            await Worker(host).ProcessDueAsync(Ct);
            var operation = Assert.Single(assistant.SubmissionsFor(requestId));
            factory.Clock.Advance(HelpdeskRequest.ClassificationRecheckDelay);
            await Worker(host).ProcessDueAsync(Ct);
            Assert.Empty(jira.IssuesLabeled(RequestLabel(requestId)));
            Assert.Empty(assistant.Canceled);

            factory.Clock.Advance(HelpdeskClassificationRequestPolicy.Wait - HelpdeskRequest.ClassificationRecheckDelay);
            await Worker(host).ProcessDueAsync(Ct);

            Assert.Equal([operation.RequestId], assistant.Canceled);
            AssertUnclassified(Assert.Single(jira.IssuesLabeled(RequestLabel(requestId))), "la IA no contestó en el minuto de espera.");
            await AssertSentUnclassifiedAsync(requestId, HelpdeskUnclassifiedReason.TimedOut);
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Theory]
    [InlineData(4, true)]
    [InlineData(6, false)]
    public async Task A_proposal_that_came_in_time_is_used_when_the_worker_looks_late_while_its_content_lasts(int minutesLater, bool classified)
    {
        var (jira, component, priority) = NewJira();
        var assistant = new SimulatedAssistant(factory.Clock);
        await using var host = Host(jira, assistant);
        var requestId = await AddAsync();
        try
        {
            await Worker(host).ProcessDueAsync(Ct);
            assistant.Complete(Assert.Single(assistant.SubmissionsFor(requestId)).RequestId, new(component, "Formularios"), new(priority, "Alta"), Reason);

            // Another request uploads a long video, or the host restarts: the worker looks again minutes after the minute.
            factory.Clock.Advance(TimeSpan.FromMinutes(minutesLater));
            await Worker(host).ProcessDueAsync(Ct);

            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId)));
            Assert.Empty(assistant.Canceled);
            if (classified)
            {
                Assert.Equal([component], ticket.ComponentIds);
                Assert.Equal(priority, ticket.PriorityId);
                var sent = await SavedAsync(requestId);
                Assert.Equal((HelpdeskRequestState.Received, HelpdeskClassificationState.Classified, 0), (sent.State, sent.ClassificationState, sent.Attempts));
            }
            else
            {
                // Past the minute and its margin the engine no longer gives the proposal.
                AssertUnclassified(ticket, "la IA no pudo clasificarlo.");
                await AssertSentUnclassifiedAsync(requestId, HelpdeskUnclassifiedReason.AssistantFailed);
            }
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task When_the_classification_throws_the_attempt_counts_as_failed_at_once_and_does_not_hold_the_reservation()
    {
        var (jira, _, _) = NewJira();
        var assistant = new SimulatedAssistant(factory.Clock) { ThrowOnNextSubmit = true };
        await using var host = Host(jira, assistant);
        var requestId = await AddAsync();
        try
        {
            await Worker(host).ProcessDueAsync(Ct);

            // «Pedida» was saved and the engine fell before taking it: nothing went to Jira, so the attempt is confirmed failed and the
            // reservation is released, instead of being held for its thirty minutes.
            var failed = await SavedAsync(requestId);
            Assert.Equal((HelpdeskClassificationState.Requested, 1, (Guid?)null, HelpdeskRequestState.Sending),
                (failed.ClassificationState, failed.Attempts, failed.LeaseOwner, failed.State));
            Assert.Equal(factory.Clock.GetUtcNow().UtcDateTime.AddMinutes(1), failed.NextAttemptAtUtc);
            Assert.Empty(jira.IssuesLabeled(RequestLabel(requestId)));

            factory.Clock.Advance(TimeSpan.FromMinutes(1));
            await Worker(host).ProcessDueAsync(Ct);

            AssertUnclassified(Assert.Single(jira.IssuesLabeled(RequestLabel(requestId))), "la IA no contestó en el minuto de espera.");
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task When_jira_rejects_the_fields_the_ticket_goes_out_at_once_without_them_and_only_once()
    {
        var (jira, component, priority) = NewJira();
        jira.RejectClassificationFields = true;
        var assistant = new SimulatedAssistant(factory.Clock);
        await using var host = Host(jira, assistant);
        var requestId = await AddAsync();
        try
        {
            await Worker(host).ProcessDueAsync(Ct);
            assistant.Complete(Assert.Single(assistant.SubmissionsFor(requestId)).RequestId, new(component, "Formularios"), new(priority, "Alta"), Reason);
            factory.Clock.Advance(HelpdeskRequest.ClassificationRecheckDelay);
            await Worker(host).ProcessDueAsync(Ct);

            AssertUnclassified(Assert.Single(jira.IssuesLabeled(RequestLabel(requestId))),
                "Jira no aceptó el componente o la prioridad que eligió la IA.");
            Assert.Equal(2, jira.CreateCalls);
            await AssertSentUnclassifiedAsync(requestId, HelpdeskUnclassifiedReason.JiraRejected);
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    [Fact]
    public async Task Two_hosts_on_the_same_request_ask_the_assistant_once_and_leave_a_single_ticket()
    {
        var (jira, component, _) = NewJira();
        var assistant = new SimulatedAssistant(factory.Clock);
        await using var first = Host(jira, assistant);
        await using var second = Host(jira, assistant);

        // Each host is built here, one after the other: two hosts built at once share the files of the factory.
        HelpdeskDispatchBackgroundService[] workers = [Worker(first), Worker(second)];
        var requestId = await AddAsync();
        try
        {
            await BothAsync(workers);
            var operation = Assert.Single(assistant.SubmissionsFor(requestId));

            factory.Clock.Advance(HelpdeskRequest.ClassificationRecheckDelay);
            await BothAsync(workers);
            assistant.Complete(operation.RequestId, new(component, "Formularios"), null, Reason);
            factory.Clock.Advance(HelpdeskRequest.ClassificationRecheckDelay);
            await BothAsync(workers);

            var ticket = Assert.Single(jira.IssuesLabeled(RequestLabel(requestId)));
            Assert.Single(assistant.SubmissionsFor(requestId));
            Assert.Equal(1, jira.CreateCalls);
            Assert.Equal([component], ticket.ComponentIds);
            Assert.Null(ticket.PriorityId);
            var sent = await SavedAsync(requestId);
            Assert.Equal((HelpdeskRequestState.Received, HelpdeskClassificationState.Classified, ticket.Key, (Guid?)operation.RequestId),
                (sent.State, sent.ClassificationState, sent.TicketKey, sent.ClassificationOperationId));
        }
        finally
        {
            await RemoveAsync(requestId);
        }
    }

    private static void AssertUnclassified(SimulatedJiraIssue ticket, string why)
    {
        Assert.Empty(ticket.ComponentIds);
        Assert.Null(ticket.PriorityId);
        Assert.Contains("Clasificación: Sin clasificar: " + why, ticket.Description, StringComparison.Ordinal);
    }

    private async Task AssertSentUnclassifiedAsync(Guid requestId, HelpdeskUnclassifiedReason reason)
    {
        var sent = await SavedAsync(requestId);
        Assert.Equal((HelpdeskRequestState.Received, HelpdeskClassificationState.Unclassified, (HelpdeskUnclassifiedReason?)reason, 0),
            (sent.State, sent.ClassificationState, sent.UnclassifiedReason, sent.Attempts));
    }

    // A project with two components and two priorities, each with its description, on the clock of the factory.
    private (SimulatedJira Jira, string Component, string Priority) NewJira()
    {
        var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);
        var component = jira.AddComponent("Formularios", "Cargar, guardar y publicar formularios.");
        jira.AddComponent("Usuarios", "Cuentas, roles e ingreso.");
        var priority = jira.AddPriority("Alta", "Nadie puede trabajar.");
        jira.AddPriority("Baja", "Molesta, pero hay otra forma de hacerlo.");
        return (jira, component, priority);
    }

    // A host of the Api over the database of the factory, with the shared Jira and assistant; the worker runs only when asked.
    private WebApplicationFactory<Program> Host(SimulatedJira jira, SimulatedAssistant assistant) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("Helpdesk:Worker:ProcessInBackground", "false")
        .ConfigureTestServices(services =>
        {
            HelpdeskTestModule.UseJira(services, jira);
            HelpdeskTestModule.UseAssistant(services, assistant);
        }));

    private static HelpdeskDispatchBackgroundService Worker(WebApplicationFactory<Program> host) =>
        host.Services.GetRequiredService<HelpdeskDispatchBackgroundService>();

    private static Task BothAsync(HelpdeskDispatchBackgroundService[] workers) =>
        Task.WhenAll(workers.Select(worker => Task.Run(() => worker.ProcessDueAsync(Ct), Ct)));

    private static string RequestLabel(Guid requestId) => $"pedido-{requestId:D}";

    // Due since long ago: its first attempt was at creation.
    private async Task<Guid> AddAsync()
    {
        var request = HelpdeskRequest.Create(HelpdeskRequestType.Problem, "No guarda el formulario", "Al tocar Guardar no pasa nada.",
            Guid.CreateVersion7(), "Ana Pruebas", "ana@example.com", "Formularios", "/forms/123", null, "abc1234", [], DateTime.UnixEpoch).Value;
        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        return request.Id;
    }

    private Task<HelpdeskRequest> SavedAsync(Guid requestId) => factory.ExecuteDbContextAsync(db =>
        db.Set<HelpdeskRequest>().AsNoTracking().SingleAsync(request => request.Id == requestId, Ct));

    private Task RemoveAsync(Guid requestId) => factory.InTransactionAsync(async services =>
    {
        var db = services.GetRequiredService<ApplicationDbContext>();
        if (await db.Set<HelpdeskRequest>().SingleOrDefaultAsync(request => request.Id == requestId, Ct) is { } request) db.Remove(request);
    });
}
