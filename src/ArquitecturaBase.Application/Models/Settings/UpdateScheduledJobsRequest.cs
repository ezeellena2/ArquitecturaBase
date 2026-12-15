using ArquitecturaBase.Domain.Settings;

namespace ArquitecturaBase.Application.Models.Settings;

public sealed record UpdateScheduledJobsRequest(long ExpectedRevision, IReadOnlyList<ScheduledJobChange> Changes);

public sealed record ScheduledJobChange(string Id, ScheduledJobPolicy Policy);
