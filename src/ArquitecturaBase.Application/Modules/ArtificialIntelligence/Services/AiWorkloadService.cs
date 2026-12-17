using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Time;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiWorkloadService(IAiUsageReader reader, ISystemSettingsReader settings, IAiModelTariffCache tariffs,
    TimeProvider timeProvider, ILogger<AiWorkloadService> logger) : IAiWorkloadService
{
    private const int FallbackDaysWindow = 62;

    public Task<Result<AiWorkloadEstimateResponse>> GetAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<AiWorkloadEstimateResponse>>(logger, "GetAiWorkloadEstimate", async () =>
        {
            var zone = BusinessDay.Zone((await settings.FindPresentationAsync(cancellationToken)).DefaultTimeZoneId);
            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            var currentMonth = BusinessMonth.Of(nowUtc, zone);
            var firstMonth = currentMonth.AddMonths(-AiWorkloadPolicy.RecentCompleteMonthsWindow);
            var months = await reader.ListRecentMonthWorkloadAsync(firstMonth, currentMonth, zone, cancellationToken);
            var today = BusinessDay.Of(nowUtc, zone);
            var startDay = BusinessDay.StartUtc(today.Day.AddDays(-FallbackDaysWindow).ToDateTime(TimeOnly.MinValue), zone);
            var days = await reader.ListDayWorkloadAsync(startDay, today.StartUtc, zone, cancellationToken);
            var summary = AiWorkloadPolicy.Calculate(nowUtc, zone, months, days);
            var publicTariffs = await tariffs.ListPublicTariffsAsync(cancellationToken);
            return new AiWorkloadEstimateResponse(summary, publicTariffs);
        });
}
