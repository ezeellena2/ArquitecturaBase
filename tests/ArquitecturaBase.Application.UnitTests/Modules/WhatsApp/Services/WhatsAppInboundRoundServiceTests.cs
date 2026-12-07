using System.Threading.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// ADR 0039 (MW2b): la vuelta de la entrada de un contacto dice cuándo hace falta otra. Lo que vence pronto (la ráfaga del agente, el
/// lock de otro, un intento cercano) espera en memoria y vuelve enseguida; lo de más adelante vuelve como un plazo, que el handler
/// programa; sin nada pendiente, ninguna. Lo que espera a la IA no cuenta: su cierre despierta al contacto. Cada espera del reloj
/// falso se observa antes de avanzarlo.
/// </summary>
public sealed class WhatsAppInboundRoundServiceTests
{
    private static readonly Guid ContactId = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_contact_with_nothing_left_asks_for_no_other_round()
    {
        var host = new Host();

        Assert.Null(await host.Service.ProcessContactAsync(ContactId, Ct));
        Assert.Equal([ContactId], host.Runs);
    }

    [Fact]
    public async Task A_source_waiting_for_its_burst_waits_two_seconds_in_memory_and_comes_back_at_once()
    {
        var host = new Host();
        host.Assistant.WaitingSource = host.NowUtc.AddSeconds(-1);

        var round = host.Service.ProcessContactAsync(ContactId, Ct);

        Assert.Equal(TimeSpan.FromSeconds(2), await host.Clock.NextTimerAsync(Ct));
        Assert.False(round.IsCompleted);
        host.Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TimeSpan.Zero, await round);
    }

    [Fact]
    public async Task A_source_that_waits_past_a_burst_is_left_to_what_it_waits_for()
    {
        var host = new Host();
        host.Assistant.WaitingSource = host.NowUtc - WhatsAppAssistantAgentLimits.BurstLimit;

        Assert.Null(await host.Service.ProcessContactAsync(ContactId, Ct));
    }

    [Fact]
    public async Task A_download_due_soon_waits_in_memory_until_its_attempt()
    {
        var host = new Host();
        host.Files.Audio = host.NowUtc.AddSeconds(4);

        var round = host.Service.ProcessContactAsync(ContactId, Ct);

        Assert.Equal(TimeSpan.FromSeconds(4), await host.Clock.NextTimerAsync(Ct));
        host.Clock.Advance(TimeSpan.FromSeconds(4));
        Assert.Equal(TimeSpan.Zero, await round);
    }

    [Fact]
    public async Task A_download_due_now_waits_the_minimum_between_two_rounds()
    {
        var host = new Host();
        host.Files.Spreadsheet = host.NowUtc;

        var round = host.Service.ProcessContactAsync(ContactId, Ct);

        Assert.Equal(TimeSpan.FromSeconds(2), await host.Clock.NextTimerAsync(Ct));
        host.Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TimeSpan.Zero, await round);
    }

    [Fact]
    public async Task The_earliest_later_attempt_comes_back_as_a_delay_to_schedule()
    {
        var host = new Host();
        host.Files.Audio = host.NowUtc.AddSeconds(90);
        host.Files.Document = host.NowUtc.AddSeconds(40);
        host.Files.Spreadsheet = host.NowUtc.AddMinutes(30);

        Assert.Equal(TimeSpan.FromSeconds(40), await host.Service.ProcessContactAsync(ContactId, Ct));
    }

    [Fact]
    public async Task A_contact_that_another_holds_is_looked_at_again_shortly_without_reading_what_waits()
    {
        var host = new Host { Outcome = WhatsAppInboundRoundOutcome.Skipped };
        host.Files.Audio = host.NowUtc.AddHours(1);

        var round = host.Service.ProcessContactAsync(ContactId, Ct);

        Assert.Equal(TimeSpan.FromSeconds(2), await host.Clock.NextTimerAsync(Ct));
        host.Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(TimeSpan.Zero, await round);
        Assert.Equal(0, host.Files.Reads);
    }

    [Fact]
    public async Task A_step_that_failed_brings_the_contact_back_in_thirty_seconds()
    {
        var host = new Host { Outcome = WhatsAppInboundRoundOutcome.Failed };

        Assert.Equal(TimeSpan.FromSeconds(30), await host.Service.ProcessContactAsync(ContactId, Ct));
    }

    [Fact]
    public async Task Stopping_during_a_wait_in_memory_cancels_it()
    {
        var host = new Host();
        host.Assistant.WaitingSource = host.NowUtc;
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var round = host.Service.ProcessContactAsync(ContactId, stopping.Token);
        await host.Clock.NextTimerAsync(Ct);
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => round);
    }

    private sealed class Host : IWhatsAppInboundProcessor
    {
        public Host() => Service = new(this, Assistant, Files, Files, Files, Clock);

        public WaitingClock Clock { get; } = new(new DateTimeOffset(2026, 12, 7, 12, 0, 0, TimeSpan.Zero));
        public DateTime NowUtc => Clock.GetUtcNow().UtcDateTime;
        public FakeWhatsAppAssistantReader Assistant { get; } = new();
        public NextAttempts Files { get; } = new();
        public WhatsAppInboundRoundOutcome Outcome { get; init; } = WhatsAppInboundRoundOutcome.Done;
        public WhatsAppInboundRoundService Service { get; }
        public List<Guid> Runs { get; } = [];

        public Task<WhatsAppInboundRoundOutcome> RunContactAsync(Guid contactId, CancellationToken cancellationToken)
        {
            Runs.Add(contactId);
            return Task.FromResult(Outcome);
        }
    }

    /// <summary>Un reloj falso que avisa cada espera que arranca, así el test la observa antes de avanzarlo.</summary>
    private sealed class WaitingClock(DateTimeOffset now) : FakeTimeProvider(now)
    {
        private readonly Channel<TimeSpan> _timers = Channel.CreateUnbounded<TimeSpan>();

        public Task<TimeSpan> NextTimerAsync(CancellationToken cancellationToken) =>
            _timers.Reader.ReadAsync(cancellationToken).AsTask().WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            _timers.Writer.TryWrite(dueTime);
            return timer;
        }
    }

    /// <summary>Cuándo vuelve cada archivo que espera su intento; lo demás de los lectores no se usa acá.</summary>
    private sealed class NextAttempts : IWhatsAppAudioReader, IWhatsAppSpreadsheetReader, IWhatsAppReceivedDocumentReader
    {
        public DateTime? Audio { get; set; }
        public DateTime? Spreadsheet { get; set; }
        public DateTime? Document { get; set; }
        public int Reads { get; private set; }

        Task<DateTime?> IWhatsAppAudioReader.FindNextAttemptAtAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) => Read(Audio);
        Task<DateTime?> IWhatsAppSpreadsheetReader.FindNextAttemptAtAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) => Read(Spreadsheet);
        Task<DateTime?> IWhatsAppReceivedDocumentReader.FindNextAttemptAtAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) => Read(Document);

        private Task<DateTime?> Read(DateTime? value)
        {
            Reads++;
            return Task.FromResult(value);
        }

        Task<IReadOnlyList<Guid>> IWhatsAppAudioReader.ListPendingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();
        Task<WhatsAppAudioSourceRow?> IWhatsAppAudioReader.FindPendingAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();
        Task<WhatsAppAudioSourceRow?> IWhatsAppAudioReader.FindAsync(Guid contactId, Guid messageId, CancellationToken ct) => throw new NotSupportedException();
        Task<IReadOnlyList<string>> IWhatsAppAudioReader.ListReferencedKeysAsync(IReadOnlyList<string> storageKeys, DateTime cutoffUtc, CancellationToken ct) => throw new NotSupportedException();
        Task<IReadOnlyList<Guid>> IWhatsAppSpreadsheetReader.ListPendingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();
        Task<WhatsAppSpreadsheetSourceRow?> IWhatsAppSpreadsheetReader.FindPendingAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();
        Task<WhatsAppSpreadsheetSourceRow?> IWhatsAppSpreadsheetReader.FindAsync(Guid contactId, Guid messageId, CancellationToken ct) => throw new NotSupportedException();
        Task<IReadOnlyList<Guid>> IWhatsAppSpreadsheetReader.ListRetainedMessageIdsAsync(IReadOnlyCollection<Guid> messageIds, DateTime cutoffUtc, CancellationToken ct) => throw new NotSupportedException();
        Task<IReadOnlyList<Guid>> IWhatsAppReceivedDocumentReader.ListPendingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();
        Task<WhatsAppReceivedDocumentSourceRow?> IWhatsAppReceivedDocumentReader.FindPendingAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) => throw new NotSupportedException();
        Task<WhatsAppReceivedDocumentSourceRow?> IWhatsAppReceivedDocumentReader.FindAsync(Guid contactId, Guid messageId, CancellationToken ct) => throw new NotSupportedException();
        Task<WhatsAppReceivedDocumentSourceRow?> IWhatsAppReceivedDocumentReader.FindByRequestAsync(Guid contactId, Guid requestId, CancellationToken ct) => throw new NotSupportedException();
        Task<IReadOnlyList<Guid>> IWhatsAppReceivedDocumentReader.ListRetainedMessageIdsAsync(IReadOnlyCollection<Guid> messageIds, DateTime cutoffUtc, CancellationToken ct) => throw new NotSupportedException();
    }
}
