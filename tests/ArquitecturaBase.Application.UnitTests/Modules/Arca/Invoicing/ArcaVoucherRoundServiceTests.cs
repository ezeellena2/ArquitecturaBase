using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Services.Invoicing;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.Modules.Arca.Invoicing;

public sealed class ArcaVoucherRoundServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Round_drains_sequences_and_pdfs_until_idle_observes_workload_and_returns_null()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero));
        var processor = new ProbeVoucherProcessor([true, true, false], [true, false, false]);
        var reader = new ProbeVoucherReader();
        var service = new ArcaVoucherRoundService(processor, reader, clock);

        var delay = await service.RunAsync(Ct);

        Assert.Null(delay);
        Assert.Equal(["cae", "pdf", "cae", "pdf", "cae", "pdf", "observe"], processor.Calls);
    }

    [Fact]
    public async Task Round_schedules_next_due_retry_and_falls_back_when_due_time_is_not_in_future()
    {
        var now = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        var clock = new FakeTimeProvider(now);
        var processor = new ProbeVoucherProcessor([false], [false]);
        var reader = new ProbeVoucherReader { NextDueAt = now.UtcDateTime.AddSeconds(45) };
        var service = new ArcaVoucherRoundService(processor, reader, clock);

        Assert.Equal(TimeSpan.FromSeconds(45), await service.RunAsync(Ct));

        reader.NextDueAt = now.UtcDateTime;
        Assert.Equal(TimeSpan.FromSeconds(30), await service.RunAsync(Ct));
    }

    private sealed class ProbeVoucherProcessor(IEnumerable<bool> caeWork, IEnumerable<bool> pdfWork) : IArcaVoucherProcessor
    {
        private readonly Queue<bool> cae = new(caeWork);
        private readonly Queue<bool> pdf = new(pdfWork);

        public List<string> Calls { get; } = [];

        public Task<bool> ProcessDueAsync(CancellationToken cancellationToken)
        {
            Calls.Add("cae");
            return Task.FromResult(cae.Count > 0 && cae.Dequeue());
        }

        public Task<bool> ProcessDuePdfsAsync(CancellationToken cancellationToken)
        {
            Calls.Add("pdf");
            return Task.FromResult(pdf.Count > 0 && pdf.Dequeue());
        }

        public Task ObserveAsync(CancellationToken cancellationToken)
        {
            Calls.Add("observe");
            return Task.CompletedTask;
        }
    }

    private sealed class ProbeVoucherReader : IArcaVoucherReader
    {
        public DateTime? NextDueAt { get; set; }

        public Task<DateTime?> FindNextDueAtAsync(DateTime nowUtc, CancellationToken cancellationToken) => Task.FromResult(NextDueAt);

        public Task<IReadOnlyList<ArcaVoucherSequenceRow>> ListDueSequencesAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ArcaVoucherWorkloadCounts> CountWorkloadAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<Guid>> ListDuePdfsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ArcaVoucherRow>> ListByRequestsAsync(IReadOnlyCollection<Guid> requestKeys, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
