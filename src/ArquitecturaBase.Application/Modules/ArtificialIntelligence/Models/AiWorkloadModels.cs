namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

/// <summary>Aggregated consultation workload of one complete business month across the installation.</summary>
public sealed record AiWorkloadMonthRow(
    DateOnly Month,
    long ConsultationRequests,
    long ProviderCalls,
    long KnownTokenRequests,
    long KnownTokenProviderCalls,
    long? KnownInputTokens,
    long? KnownOutputTokens,
    long? CachedInputTokens,
    long? CacheWriteTokens);

/// <summary>Aggregated consultation workload of one business day across the installation.</summary>
public sealed record AiWorkloadDayRow(
    DateOnly Day,
    long ConsultationRequests,
    long ProviderCalls,
    long KnownTokenRequests,
    long KnownTokenProviderCalls,
    long? KnownInputTokens,
    long? KnownOutputTokens,
    long? CachedInputTokens,
    long? CacheWriteTokens);

/// <summary>
/// Historical consultation averages of the installation, used by Configuración › Inteligencia artificial to compare candidate models on
/// the same real workload without manual prices or inference calls.
/// </summary>
public sealed record AiWorkloadSummaryResponse(
    bool HasSufficientData,
    bool LimitedSample,
    string? SampleMonth,
    int SampleDays,
    long TotalConsultations,
    decimal? AverageDailyConsultations,
    decimal? ProjectedMonthlyConsultations,
    decimal? AverageInputTokensPerConsultation,
    decimal? AverageOutputTokensPerConsultation,
    decimal? AverageCachedInputTokensPerConsultation,
    decimal? AverageCacheWriteTokensPerConsultation,
    decimal? AverageProviderCallsPerConsultation)
{
    public static AiWorkloadSummaryResponse Insufficient { get; } =
        new(false, false, null, 0, 0, null, null, null, null, null, null, null);
}

public sealed record AiModelTariffResponse(string Id, string? CanonicalSlug, AiModelPricingResponse Pricing);

public sealed record AiWorkloadEstimateResponse(
    AiWorkloadSummaryResponse Workload,
    IReadOnlyList<AiModelTariffResponse> Tariffs);
