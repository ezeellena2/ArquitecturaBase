using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

public sealed class AiWorkloadPolicyTests
{
    private static readonly TimeZoneInfo BuenosAires = TimeZoneInfo.FindSystemTimeZoneById("America/Argentina/Buenos_Aires");

    [Fact]
    public void Prefers_the_last_complete_month_with_recent_activity_counting_zero_request_days_and_separating_consultations_from_provider_calls()
    {
        var nowUtc = new DateTime(2026, 12, 17, 15, 0, 0, DateTimeKind.Utc);
        AiWorkloadMonthRow[] months =
        [
            // November 2026 has 30 days. 60 consultations across the month (some days had zero), 58 reported full usage with 116 API calls.
            new(new DateOnly(2026, 11, 1), ConsultationRequests: 60, ProviderCalls: 120, KnownTokenRequests: 58,
                KnownTokenProviderCalls: 116, KnownInputTokens: 580_000, KnownOutputTokens: 58_000,
                CachedInputTokens: 290_000, CacheWriteTokens: 0),
        ];
        AiWorkloadDayRow[] currentMonthDays =
        [
            new(new DateOnly(2026, 12, 10), ConsultationRequests: 10, ProviderCalls: 20, KnownTokenRequests: 10,
                KnownTokenProviderCalls: 20, KnownInputTokens: 100_000, KnownOutputTokens: 10_000,
                CachedInputTokens: null, CacheWriteTokens: null),
        ];

        var workload = AiWorkloadPolicy.Calculate(nowUtc, BuenosAires, months, currentMonthDays);

        Assert.True(workload.HasSufficientData);
        Assert.False(workload.LimitedSample);
        Assert.Equal("2026-11", workload.SampleMonth);
        Assert.Equal(30, workload.SampleDays);
        Assert.Equal(60, workload.TotalConsultations);
        Assert.Equal(2m, workload.AverageDailyConsultations);
        Assert.Equal(60m, workload.ProjectedMonthlyConsultations);
        Assert.Equal(10_000m, workload.AverageInputTokensPerConsultation);
        Assert.Equal(1_000m, workload.AverageOutputTokensPerConsultation);
        Assert.Equal(5_000m, workload.AverageCachedInputTokensPerConsultation);
        Assert.Equal(2m, workload.AverageProviderCallsPerConsultation);
    }

    [Fact]
    public void Falls_back_to_available_complete_days_including_silent_days_and_marks_the_sample_as_limited()
    {
        // Today in Buenos Aires is 2026-12-17. Complete days from first active day (Dec 10) through yesterday (Dec 16) = 7 days.
        var nowUtc = new DateTime(2026, 12, 17, 15, 0, 0, DateTimeKind.Utc);
        AiWorkloadDayRow[] days =
        [
            new(new DateOnly(2026, 12, 10), 6, 12, 6, 12, 60_000, 6_000, null, null),
            // Dec 11..15 had zero consultations and still count in the 7 complete days.
            new(new DateOnly(2026, 12, 16), 8, 23, 8, 23, 80_000, 8_000, null, null),
            // Today (Dec 17) is incomplete and must not skew the daily rate.
            new(new DateOnly(2026, 12, 17), 50, 100, 50, 100, 500_000, 50_000, null, null),
        ];

        var workload = AiWorkloadPolicy.Calculate(nowUtc, BuenosAires, [], days);

        Assert.True(workload.HasSufficientData);
        Assert.True(workload.LimitedSample);
        Assert.Null(workload.SampleMonth);
        Assert.Equal(7, workload.SampleDays);
        Assert.Equal(14, workload.TotalConsultations);
        Assert.Equal(2m, workload.AverageDailyConsultations);
        Assert.Equal(60m, workload.ProjectedMonthlyConsultations);
        Assert.Equal(10_000m, workload.AverageInputTokensPerConsultation);
        Assert.Equal(1_000m, workload.AverageOutputTokensPerConsultation);
        Assert.Equal(2.5m, workload.AverageProviderCallsPerConsultation);
        Assert.Null(workload.AverageCachedInputTokensPerConsultation);
    }

    [Fact]
    public void Reports_insufficient_data_without_complete_days_or_without_known_token_usage()
    {
        var nowUtc = new DateTime(2026, 12, 17, 15, 0, 0, DateTimeKind.Utc);
        var onlyToday = AiWorkloadPolicy.Calculate(nowUtc, BuenosAires, [],
            [new(new DateOnly(2026, 12, 17), 5, 5, 5, 5, 10_000, 1_000, null, null)]);
        var unknownTokens = AiWorkloadPolicy.Calculate(nowUtc, BuenosAires,
            [new(new DateOnly(2026, 11, 1), 10, 10, 0, 0, null, null, null, null)], []);

        Assert.False(onlyToday.HasSufficientData);
        Assert.False(unknownTokens.HasSufficientData);
        Assert.Null(unknownTokens.AverageInputTokensPerConsultation);
        Assert.Null(unknownTokens.AverageOutputTokensPerConsultation);
    }

    [Fact]
    public void Summarizes_turn_workload_excluding_technical_audio_and_document_operations()
    {
        AiUsageTurnRow[] turns =
        [
            new(new DateTime(2026, 11, 5, 12, 0, 0, DateTimeKind.Utc), AiProvider.OpenAI, "gpt-4.1", false, 3_000, 300, null)
                { ProviderSteps = 2, CachedInputTokens = 1_000, IsTechnical = false },
            new(new DateTime(2026, 11, 6, 12, 0, 0, DateTimeKind.Utc), AiProvider.OpenAI, "gpt-4.1", true, 500, null, null)
                { ProviderSteps = 2, IsTechnical = false },
            new(new DateTime(2026, 11, 6, 12, 1, 0, DateTimeKind.Utc), AiProvider.OpenAI, "gpt-transcribe", true, null, null, 45m)
                { ProviderSteps = 1, IsTechnical = true },
            new(new DateTime(2026, 11, 6, 12, 2, 0, DateTimeKind.Utc), AiProvider.OpenAI, "gpt-vision", false, 8_000, 400, null)
                { ProviderSteps = 1, IsTechnical = true },
        ];

        var months = AiUsagePolicy.Summarize(turns, BuenosAires);

        var text = Assert.Single(months, row => row.Usage.Model == "gpt-4.1");
        Assert.Equal(2, text.ConsultationRequests);
        Assert.Equal(4, text.ProviderCalls);
        Assert.Equal(1, text.KnownTokenRequests);
        Assert.Equal(2, text.KnownTokenProviderCalls);
        Assert.Equal(3_000, text.KnownInputTokens);
        Assert.Equal(300, text.KnownOutputTokens);
        Assert.Equal(1_000, text.CachedInputTokens);

        var transcribe = Assert.Single(months, row => row.Usage.Model == "gpt-transcribe");
        Assert.Equal(0, transcribe.ConsultationRequests);
        var vision = Assert.Single(months, row => row.Usage.Model == "gpt-vision");
        Assert.Equal(0, vision.ConsultationRequests);
    }
}
