using ArquitecturaBase.Application.Common.Time;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Persistence.Readers;

internal sealed class AiUsageReader(ApplicationDbContext dbContext) : IAiUsageReader
{
    public async Task<IReadOnlyList<AiUsageRow>> ListMonthAsync(DateOnly month, DateTime startUtc, DateTime endUtc, CancellationToken cancellationToken)
    {
        var kept = await dbContext.Set<AiUsageMonth>().AsNoTracking().Where(x => x.Month == month)
            .Select(x => new AiUsageRow(x.Provider, x.Model, x.Requests, x.UnknownUsageRequests, x.InputTokens, x.OutputTokens, x.AudioSeconds))
            .ToListAsync(cancellationToken);
        // PR12: a turn counts once it reached the provider, also one of a retired conversation that the filters hide until it is deleted.
        // SUM gives no null in EF, so how many reported each amount says whether it is known.
        var alive = await dbContext.Set<AiAssistantTurn>().AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.SubmittedAtUtc >= startUtc && x.SubmittedAtUtc < endUtc && x.ProviderSteps > 0)
            .GroupBy(x => new { x.Provider, x.Model })
            .Select(g => new
            {
                g.Key.Provider, g.Key.Model, Requests = g.LongCount(), Unknown = g.LongCount(x => x.UsageUnknown && x.AudioSeconds == null),
                Input = g.Sum(x => x.InputTokens ?? 0), InputKnown = g.Count(x => x.InputTokens != null),
                Output = g.Sum(x => x.OutputTokens ?? 0), OutputKnown = g.Count(x => x.OutputTokens != null),
                Audio = g.Sum(x => x.AudioSeconds ?? 0), AudioKnown = g.Count(x => x.AudioSeconds != null),
            })
            .ToListAsync(cancellationToken);
        // I4: a provider a newer version saved reads Unsupported; it is not shown until a version that knows it.
        return AiUsagePolicy.Combine(kept.Concat(alive.Where(x => AiProviders.IsSupported(x.Provider)).Select(x => new AiUsageRow(x.Provider,
            x.Model, x.Requests, x.Unknown, x.InputKnown > 0 ? x.Input : null, x.OutputKnown > 0 ? x.Output : null, x.AudioKnown > 0 ? x.Audio : null))));
    }

    public async Task<IReadOnlyList<AiModelPriceRow>> ListPricesAsync(CancellationToken cancellationToken) =>
        await dbContext.Set<AiModelPrice>().AsNoTracking()
            .Select(x => new AiModelPriceRow(x.Provider, x.Model, x.InputUsdPerMillion, x.OutputUsdPerMillion, x.AudioUsdPerMinute, x.Revision))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<AiWorkloadMonthRow>> ListRecentMonthWorkloadAsync(DateOnly firstMonth, DateOnly currentMonth,
        TimeZoneInfo zone, CancellationToken cancellationToken)
    {
        var keptRows = await dbContext.Set<AiUsageMonth>().AsNoTracking()
            .Where(x => x.Month >= firstMonth && x.Month < currentMonth)
            .Select(x => new
            {
                x.Month, x.Provider, x.Requests, x.UnknownUsageRequests, x.InputTokens, x.OutputTokens, x.AudioSeconds,
                x.ConsultationRequests, x.ProviderCalls, x.KnownTokenRequests, x.KnownTokenProviderCalls,
                x.KnownInputTokens, x.KnownOutputTokens, x.CachedInputTokens, x.CacheWriteTokens,
            })
            .ToListAsync(cancellationToken);

        var startUtc = BusinessMonth.Bounds(firstMonth, zone).StartUtc;
        var endUtc = BusinessMonth.Bounds(currentMonth, zone).StartUtc;
        var liveTurns = await ReadLiveConsultationTurnsAsync(startUtc, endUtc, cancellationToken);

        var parts = new List<AiWorkloadMonthRow>();
        foreach (var row in keptRows.Where(x => AiProviders.IsSupported(x.Provider)))
        {
            if (row.ConsultationRequests is { } consultations)
            {
                parts.Add(new(row.Month, consultations, row.ProviderCalls ?? consultations, row.KnownTokenRequests ?? 0,
                    row.KnownTokenProviderCalls ?? 0, row.KnownInputTokens, row.KnownOutputTokens,
                    row.CachedInputTokens, row.CacheWriteTokens));
            }
            else if (!(row.AudioSeconds is not null && row.InputTokens is null && row.OutputTokens is null))
            {
                var allKnown = row.UnknownUsageRequests == 0 && row.InputTokens is not null && row.OutputTokens is not null;
                parts.Add(new(row.Month, row.Requests, row.Requests, allKnown ? row.Requests : 0, allKnown ? row.Requests : 0,
                    allKnown ? row.InputTokens : null, allKnown ? row.OutputTokens : null, null, null));
            }
        }

        foreach (var group in liveTurns.GroupBy(turn => BusinessMonth.Of(turn.SubmittedAtUtc, zone)))
            parts.Add(SummarizeLiveGroup(group, (month, c, pc, kr, kpc, ki, ko, ci, cw) => new AiWorkloadMonthRow(month, c, pc, kr, kpc, ki, ko, ci, cw)));

        return
        [
            .. parts.GroupBy(x => x.Month)
                .Select(g => new AiWorkloadMonthRow(
                    g.Key,
                    g.Sum(x => x.ConsultationRequests),
                    g.Sum(x => x.ProviderCalls),
                    g.Sum(x => x.KnownTokenRequests),
                    g.Sum(x => x.KnownTokenProviderCalls),
                    SumKnown(g.Select(x => x.KnownInputTokens)),
                    SumKnown(g.Select(x => x.KnownOutputTokens)),
                    SumKnown(g.Select(x => x.CachedInputTokens)),
                    SumKnown(g.Select(x => x.CacheWriteTokens))))
                .OrderBy(x => x.Month),
        ];
    }

    public async Task<IReadOnlyList<AiWorkloadDayRow>> ListDayWorkloadAsync(DateTime startUtc, DateTime endUtc,
        TimeZoneInfo zone, CancellationToken cancellationToken)
    {
        var liveTurns = await ReadLiveConsultationTurnsAsync(startUtc, endUtc, cancellationToken);
        return
        [
            .. liveTurns.GroupBy(turn => BusinessDay.Of(turn.SubmittedAtUtc, zone).Day)
                .Select(group => SummarizeLiveGroup(group, (day, c, pc, kr, kpc, ki, ko, ci, cw) => new AiWorkloadDayRow(day, c, pc, kr, kpc, ki, ko, ci, cw)))
                .OrderBy(x => x.Day),
        ];
    }

    private async Task<List<LiveTurnProjection>> ReadLiveConsultationTurnsAsync(DateTime startUtc, DateTime endUtc, CancellationToken cancellationToken)
    {
        var rows = await dbContext.Set<AiAssistantTurn>().AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.SubmittedAtUtc >= startUtc && x.SubmittedAtUtc < endUtc && x.ProviderSteps > 0)
            .Select(x => new LiveTurnProjection(x.SubmittedAtUtc, x.Provider, x.ProviderSteps, x.UsageUnknown,
                x.InputTokens, x.OutputTokens, x.CachedInputTokens, x.CacheWriteTokens, x.AudioSeconds, x.IsTechnical))
            .ToListAsync(cancellationToken);
        return rows.Where(x => AiProviders.IsSupported(x.Provider) && x.IsTechnical != true
            && !(x.AudioSeconds is not null && x.InputTokens is null && x.OutputTokens is null)).ToList();
    }

    private static T SummarizeLiveGroup<TKey, T>(IGrouping<TKey, LiveTurnProjection> group,
        Func<TKey, long, long, long, long, long?, long?, long?, long?, T> create)
    {
        var known = group.Where(x => !x.UsageUnknown && x.InputTokens is not null && x.OutputTokens is not null).ToArray();
        return create(
            group.Key,
            group.LongCount(),
            group.Sum(x => (long)x.ProviderSteps),
            known.LongLength,
            known.Sum(x => (long)x.ProviderSteps),
            SumKnown(known.Select(x => x.InputTokens)),
            SumKnown(known.Select(x => x.OutputTokens)),
            SumKnown(known.Select(x => x.CachedInputTokens)),
            SumKnown(known.Select(x => x.CacheWriteTokens)));
    }

    private static long? SumKnown(IEnumerable<long?> values) =>
        values.Aggregate((long?)null, (sum, value) => value is { } known ? checked((sum ?? 0) + known) : sum);

    private sealed record LiveTurnProjection(DateTime SubmittedAtUtc, AiProvider Provider, int ProviderSteps, bool UsageUnknown,
        long? InputTokens, long? OutputTokens, long? CachedInputTokens, long? CacheWriteTokens, decimal? AudioSeconds, bool? IsTechnical);
}
