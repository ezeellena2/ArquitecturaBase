using System.Collections.Concurrent;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// ADR 0050 (MW2d): un envío que se guarda despierta la vuelta de la salida de su contacto con un aviso de RabbitMQ, sin un worker que
/// busque el envío más viejo cada 2 s; si la vuelta pide otra enseguida, la hay; los avisos de un mismo contacto van de a uno, en su
/// partición; y al arrancar, un contacto con un envío esperando recibe el suyo. La vuelta es una sonda: lo que manda la prueban el
/// procesador y los tests de la salida. Cada test usa la base de su escenario.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppOutgoingPendingTests(ApiFactory factory)
{
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_queued_send_wakes_the_round_of_its_contact()
    {
        await using var scenario = await WhatsAppFormActionScenario.CreateAsync(factory, Ct);
        var probe = new RoundProbe();
        await using var api = await StartedAsync(scenario, probe);
        var recipient = await scenario.RecipientAsync(factory.Clock.GetUtcNow().UtcDateTime, Ct);

        await NoticeAsync(api, recipient.UserId, "Visita recibida");

        Assert.Equal(recipient.ContactId, await probe.NextAsync(Promptly, Ct));
    }

    [Fact]
    public async Task A_round_that_asks_for_another_one_at_once_gets_it()
    {
        await using var scenario = await WhatsAppFormActionScenario.CreateAsync(factory, Ct);
        var probe = new RoundProbe(TimeSpan.Zero, null);
        await using var api = await StartedAsync(scenario, probe);
        var recipient = await scenario.RecipientAsync(factory.Clock.GetUtcNow().UtcDateTime, Ct);

        await NoticeAsync(api, recipient.UserId, "Visita recibida");

        Assert.Equal(recipient.ContactId, await probe.NextAsync(Promptly, Ct));
        Assert.Equal(recipient.ContactId, await probe.NextAsync(Promptly, Ct));
        Assert.Equal(2, probe.Rounds);
    }

    [Fact]
    public async Task Two_notices_of_the_same_contact_never_run_at_the_same_time()
    {
        await using var scenario = await WhatsAppFormActionScenario.CreateAsync(factory, Ct);
        var probe = new RoundProbe(null, null) { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var api = await StartedAsync(scenario, probe);
        var recipient = await scenario.RecipientAsync(factory.Clock.GetUtcNow().UtcDateTime, Ct);

        await NoticeAsync(api, recipient.UserId, "Visita recibida");
        Assert.Equal(recipient.ContactId, await probe.NextAsync(Promptly, Ct));
        await NoticeAsync(api, recipient.UserId, "Otra visita");
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);

        Assert.Equal(1, probe.Rounds);
        probe.Hold.SetResult();
        Assert.Equal(recipient.ContactId, await probe.NextAsync(Promptly, Ct));
        Assert.Equal(1, probe.MostAtOnce);
    }

    [Fact]
    public async Task A_contact_with_a_send_waiting_gets_its_notice_when_the_api_starts()
    {
        // El escenario guarda y publica el aviso. El envío queda en espera hasta que arranque el consumidor.
        await using var scenario = await WhatsAppFormActionScenario.CreateAsync(factory, Ct);
        var recipient = await scenario.RecipientAsync(factory.Clock.GetUtcNow().UtcDateTime, Ct);
        await NoticeAsync(scenario.Host, recipient.UserId, "Visita recibida");
        await DispatchProbe.CompleteContactNoticesBeforeRestartAsync(scenario.Host.Services, "whatsapp-outgoing-", recipient.ContactId, Ct);
        var probe = new RoundProbe();

        await using var api = Api(scenario, probe);
        _ = api.Server;

        Assert.Equal(recipient.ContactId, await probe.NextAsync(Promptly, Ct));
    }

    private static WebApplicationFactory<Program> Api(WhatsAppFormActionScenario scenario, RoundProbe probe) =>
        scenario.Host.WithWebHostBuilder(builder => builder
            .UseSetting("WhatsApp:ProcessOutgoingInBackground", "true")
            .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IWhatsAppOutgoingRoundService>(probe))));

    // Arranca la copia con la salida prendida y espera su barrido de arranque, así no suma un aviso a los del test.
    private static async Task<WebApplicationFactory<Program>> StartedAsync(WhatsAppFormActionScenario scenario, RoundProbe probe)
    {
        var api = Api(scenario, probe);
        var startup = api.Services.GetServices<IHostedService>().OfType<WhatsAppOutgoingStartup>().Single();
        await (startup.ExecuteTask ?? Task.CompletedTask).WaitAsync(Promptly, Ct);
        return api;
    }

    private static async Task NoticeAsync(WebApplicationFactory<Program> api, Guid userId, string text)
    {
        await using var scope = api.Services.CreateAsyncScope();
        var queued = await scope.ServiceProvider.GetServices<IStructuredRecordActionChannel>().Single(channel => channel.ChannelId == "phone")
            .EnqueueAsync(new StructuredRecordActionMessage(Guid.NewGuid(), userId, text), Ct);
        Assert.Equal(StructuredRecordActionState.Pending, queued.State);
    }

    /// <summary>
    /// Anota cada vuelta, cuántas corren a la vez, y devuelve, en orden, lo que el test pide que diga cada una; la primera puede quedar
    /// retenida hasta que el test la suelte.
    /// </summary>
    private sealed class RoundProbe(params TimeSpan?[] answers) : IWhatsAppOutgoingRoundService
    {
        private readonly ConcurrentQueue<TimeSpan?> _answers = new(answers);
        private readonly Channel<Guid> _rounds = Channel.CreateUnbounded<Guid>();
        private int _count;
        private int _running;
        private int _mostAtOnce;

        public TaskCompletionSource? Hold { get; init; }
        public int Rounds => Volatile.Read(ref _count);
        public int MostAtOnce => Volatile.Read(ref _mostAtOnce);

        public async Task<TimeSpan?> ProcessContactAsync(Guid contactId, CancellationToken cancellationToken)
        {
            var round = Interlocked.Increment(ref _count);
            var running = Interlocked.Increment(ref _running);
            InterlockedMax(ref _mostAtOnce, running);
            _rounds.Writer.TryWrite(contactId);
            try
            {
                if (round == 1 && Hold is { } hold) await hold.Task.WaitAsync(cancellationToken);
                return _answers.TryDequeue(out var answer) ? answer : null;
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }

        public async Task<Guid> NextAsync(TimeSpan patience, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(patience);
            return await _rounds.Reader.ReadAsync(timeout.Token);
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;
            while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current)
            {
            }
        }
    }
}
