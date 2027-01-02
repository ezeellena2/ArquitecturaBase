using System.Globalization;
using ArquitecturaBase.Application.Common.Time;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Reports;

namespace ArquitecturaBase.Application.Services.Reports;

/// <summary>What was asked of a report, with whom it is read for: its language and the zone of its profile, or the one of the business.</summary>
internal sealed class ReportQueryPolicy(IUserReader users, ISystemSettingsReader settings)
{
    public static string Culture => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";

    public async Task<ReportQuery> OfAsync(Guid userId, IReportFilterRequest request, int limit, bool forScreen, bool withDetail, CancellationToken cancellationToken)
    {
        var account = await users.FindByIdAsync(userId, cancellationToken);
        var zone = TimeZoneInfo.TryFindSystemTimeZoneById(account?.TimeZoneId ?? "", out var own) ? own
            : BusinessDay.Zone((await settings.FindPresentationAsync(cancellationToken)).DefaultTimeZoneId);
        return new(userId, Culture, zone, limit)
        {
            Tab = request.Tab,
            ForScreen = forScreen,
            WithDetail = withDetail,
            Refresh = request is SearchReportRequest { Refresh: true },
            Filters = request.Filters.Where(filter => filter.Value.Count > 0).ToDictionary(StringComparer.Ordinal),
            Search = string.IsNullOrWhiteSpace(request.Search) ? null : request.Search.Trim(),
            Sort = request.Sort,
        };
    }
}
