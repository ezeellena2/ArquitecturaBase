using ArquitecturaBase.Domain.Settings;

namespace ArquitecturaBase.Application.Models.Settings;

public sealed record ScheduledJobsSettingsResponse(long Revision, IReadOnlyList<ScheduledJobSettingsResponse> Jobs);

public sealed record ScheduledJobSettingsResponse(string Id, long Revision, ScheduledJobMode Mode, ScheduledJobFrequency Frequency,
    string DefaultCron, DateTime? LastExecutionUtc, DateTime? NextExecutionUtc);
