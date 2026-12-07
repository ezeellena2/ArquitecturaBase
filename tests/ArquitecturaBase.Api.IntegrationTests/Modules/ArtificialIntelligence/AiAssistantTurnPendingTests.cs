using System.Collections.Concurrent;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ArtificialIntelligence;

/// <summary>
/// ADR 0039 (MW2c): aceptar un turno despierta la cola del asistente con un aviso de Wolverine, sin carriles que pregunten cada
/// segundo; si la vuelta pide otra enseguida, la hay; una copia que arranca avisa por los turnos que esperan; y el cierre del turno
/// queda programado para cuando deja de esperar. La vuelta es una sonda: lo que hace con el turno lo prueban el coordinador y el
/// despacho. Cada test usa su propia base, así los pendientes y los avisos de otros tests no se mezclan con los suyos.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class AiAssistantTurnPendingTests(ApiFactory factory)
{
    // Muy por debajo de la revisión de 30 s de Wolverine: el aviso sale en el acto.
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);

    private const string Question = "¿Cuántos usuarios activos hay?";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_accepted_turn_wakes_the_assistant_queue()
    {
        var probe = new TurnProbe();
        await using var scenario = await ScenarioAsync(probe);

        await scenario.SubmitAsync(Guid.NewGuid(), Question);

        await probe.NextAsync(Promptly, Ct);
        Assert.Equal(1, probe.Calls);
    }

    [Fact]
    public async Task A_round_that_asks_for_another_one_at_once_gets_it()
    {
        var probe = new TurnProbe(TimeSpan.Zero, null);
        await using var scenario = await ScenarioAsync(probe);

        await scenario.SubmitAsync(Guid.NewGuid(), Question);

        await probe.NextAsync(Promptly, Ct);
        await probe.NextAsync(Promptly, Ct);
        Assert.Equal(2, probe.Calls);
    }

    [Fact]
    public async Task A_copy_that_starts_with_a_turn_waiting_sends_its_notice()
    {
        var probe = new TurnProbe();
        await using var scenario = await ScenarioAsync(probe);
        await scenario.SubmitAsync(Guid.NewGuid(), Question);
        await probe.NextAsync(Promptly, Ct);

        // La sonda no tomó el turno, que sigue esperando: la otra copia lo encuentra al arrancar.
        await using var restarted = scenario.CreateAdditionalHost();
        _ = restarted.Server;

        await probe.NextAsync(Promptly, Ct);
    }

    [Fact]
    public async Task Accepting_a_turn_schedules_its_close_for_when_it_stops_waiting()
    {
        // El reloj de la copia va una hora adelante del real: el cierre queda guardado en Wolverine para su hora, sin salir.
        var now = TimeProvider.System.GetUtcNow();
        var clock = new FakeTimeProvider(new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero).AddHours(1));
        await using var scenario = await ScenarioAsync(new TurnProbe(), clock);

        var accepted = await scenario.SubmitAsync(Guid.NewGuid(), Question);

        var conversationId = accepted.GetProperty("conversationId").GetGuid();
        var (turnId, submittedAtUtc) = await scenario.ScopeAsync(async services =>
        {
            var turn = await services.GetRequiredService<ApplicationDbContext>().Set<AiAssistantTurn>().AsNoTracking()
                .SingleAsync(turn => turn.ConversationId == conversationId, Ct);
            return (turn.Id, turn.SubmittedAtUtc);
        });
        var scheduled = await scenario.ScopeAsync(services => services.GetRequiredService<ApplicationDbContext>().Database
            .SqlQuery<DateTimeOffset>($"""
                SELECT execution_time AS "Value" FROM wolverine.wolverine_incoming_envelopes
                WHERE status = 'Scheduled' AND message_type LIKE '%AiAssistantTurnDue%'
                AND position(convert_to({turnId.ToString()}, 'UTF8') in body) > 0
                """)
            .ToListAsync(Ct));
        var pendingSeconds = new AiAssistantLimits().PendingSeconds;
        Assert.Equal(new DateTimeOffset(submittedAtUtc, TimeSpan.Zero).AddSeconds(pendingSeconds), Assert.Single(scheduled));
    }

    private Task<AiAssistantExecutionScenario> ScenarioAsync(TurnProbe probe, TimeProvider? clock = null) =>
        AiAssistantExecutionScenario.CreateAsync(factory, AiProvider.OpenAI, "users.summary", services =>
        {
            services.Replace(ServiceDescriptor.Singleton<IAiAssistantTurnService>(probe));
            if (clock is not null) services.Replace(ServiceDescriptor.Singleton(clock));
        }, host => host.UseSetting("ArtificialIntelligence:Assistant:ProcessInBackground", "true"));

    /// <summary>Anota cada vuelta y devuelve, en orden, lo que el test pide que diga; después, que no hace falta otra.</summary>
    private sealed class TurnProbe(params TimeSpan?[] answers) : IAiAssistantTurnService
    {
        private readonly ConcurrentQueue<TimeSpan?> _answers = new(answers);
        private readonly Channel<int> _rounds = Channel.CreateUnbounded<int>();
        private int _count;

        public int Calls => Volatile.Read(ref _count);

        public Task<TimeSpan?> ProcessNextAsync(CancellationToken cancellationToken)
        {
            var round = Interlocked.Increment(ref _count);
            var answer = _answers.TryDequeue(out var next) ? next : null;
            _rounds.Writer.TryWrite(round);
            return Task.FromResult(answer);
        }

        public async Task NextAsync(TimeSpan patience, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(patience);
            await _rounds.Reader.ReadAsync(timeout.Token);
        }
    }
}
