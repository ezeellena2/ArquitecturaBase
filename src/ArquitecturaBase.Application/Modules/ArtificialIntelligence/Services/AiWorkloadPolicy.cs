using ArquitecturaBase.Application.Common.Time;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

/// <summary>
/// Selects the historical consultation window of the installation (preferring the most recent complete month with activity, counting silent
/// days, or falling back to available complete business days as a limited sample) and computes per-consultation averages without treating
/// missing token reports as zero.
/// </summary>
public static class AiWorkloadPolicy
{
    public const int RecentCompleteMonthsWindow = 3;
    public const int ProjectedMonthDays = 30;

    public static AiWorkloadSummaryResponse Calculate(DateTime nowUtc, TimeZoneInfo zone,
        IReadOnlyList<AiWorkloadMonthRow> recentMonths, IReadOnlyList<AiWorkloadDayRow> availableDays)
    {
        ArgumentNullException.ThrowIfNull(zone);
        ArgumentNullException.ThrowIfNull(recentMonths);
        ArgumentNullException.ThrowIfNull(availableDays);

        var currentMonth = BusinessMonth.Of(nowUtc, zone);
        var earliestCompleteMonth = currentMonth.AddMonths(-RecentCompleteMonthsWindow);
        var completeMonth = recentMonths
            .Where(sample => sample.Month < currentMonth && sample.Month >= earliestCompleteMonth
                && sample.ConsultationRequests > 0 && sample.KnownTokenRequests > 0
                && sample.KnownInputTokens is not null && sample.KnownOutputTokens is not null)
            .OrderByDescending(sample => sample.Month)
            .FirstOrDefault();

        if (completeMonth is not null)
        {
            var daysInMonth = DateTime.DaysInMonth(completeMonth.Month.Year, completeMonth.Month.Month);
            return BuildSummary(
                limitedSample: false,
                sampleMonth: BusinessMonth.Format(completeMonth.Month),
                sampleDays: daysInMonth,
                totalConsultations: completeMonth.ConsultationRequests,
                providerCalls: completeMonth.ProviderCalls,
                knownTokenRequests: completeMonth.KnownTokenRequests,
                knownTokenProviderCalls: completeMonth.KnownTokenProviderCalls,
                knownInputTokens: completeMonth.KnownInputTokens!.Value,
                knownOutputTokens: completeMonth.KnownOutputTokens!.Value,
                cachedInputTokens: completeMonth.CachedInputTokens,
                cacheWriteTokens: completeMonth.CacheWriteTokens);
        }

        var today = BusinessDay.Of(nowUtc, zone).Day;
        var completeDays = availableDays
            .Where(sample => sample.Day < today && sample.ConsultationRequests > 0)
            .OrderBy(sample => sample.Day)
            .ToArray();
        if (completeDays.Length == 0) return AiWorkloadSummaryResponse.Insufficient;

        var yesterday = today.AddDays(-1);
        var spanDays = yesterday.DayNumber - completeDays[0].Day.DayNumber + 1;
        var total = completeDays.Sum(sample => sample.ConsultationRequests);
        var calls = completeDays.Sum(sample => sample.ProviderCalls);
        var knownRequests = completeDays.Sum(sample => sample.KnownTokenRequests);
        var knownCalls = completeDays.Sum(sample => sample.KnownTokenProviderCalls);
        var knownInput = SumKnown(completeDays.Select(sample => sample.KnownInputTokens));
        var knownOutput = SumKnown(completeDays.Select(sample => sample.KnownOutputTokens));
        if (spanDays <= 0 || total <= 0 || knownRequests <= 0 || knownInput is null || knownOutput is null)
            return AiWorkloadSummaryResponse.Insufficient;

        return BuildSummary(
            limitedSample: true,
            sampleMonth: null,
            sampleDays: spanDays,
            totalConsultations: total,
            providerCalls: calls,
            knownTokenRequests: knownRequests,
            knownTokenProviderCalls: knownCalls,
            knownInputTokens: knownInput.Value,
            knownOutputTokens: knownOutput.Value,
            cachedInputTokens: SumKnown(completeDays.Select(sample => sample.CachedInputTokens)),
            cacheWriteTokens: SumKnown(completeDays.Select(sample => sample.CacheWriteTokens)));
    }

    private static AiWorkloadSummaryResponse BuildSummary(bool limitedSample, string? sampleMonth, int sampleDays,
        long totalConsultations, long providerCalls, long knownTokenRequests, long knownTokenProviderCalls,
        long knownInputTokens, long knownOutputTokens, long? cachedInputTokens, long? cacheWriteTokens)
    {
        var daily = (decimal)totalConsultations / sampleDays;
        var monthly = (decimal)totalConsultations * ProjectedMonthDays / sampleDays;
        var input = (decimal)knownInputTokens / knownTokenRequests;
        var output = (decimal)knownOutputTokens / knownTokenRequests;
        var cached = cachedInputTokens is { } read ? (decimal)read / knownTokenRequests : (decimal?)null;
        var written = cacheWriteTokens is { } write ? (decimal)write / knownTokenRequests : (decimal?)null;
        decimal? calls = knownTokenProviderCalls > 0
            ? (decimal)knownTokenProviderCalls / knownTokenRequests
            : providerCalls > 0 ? (decimal)providerCalls / totalConsultations : null;
        return new AiWorkloadSummaryResponse(true, limitedSample, sampleMonth, sampleDays, totalConsultations,
            daily, monthly, input, output, cached, written, calls);
    }

    private static long? SumKnown(IEnumerable<long?> values) =>
        values.Aggregate((long?)null, (sum, value) => value is { } known ? checked((sum ?? 0) + known) : sum);
}
