using System.ComponentModel.DataAnnotations;
using ArquitecturaBase.Domain.Settings;

namespace ArquitecturaBase.Api.Contracts.Settings;

public sealed record UpdateScheduledJobsHttpRequest(
    [Required] long? ExpectedRevision,
    [Required] IReadOnlyList<ScheduledJobHttpChange?> Changes);

public sealed record ScheduledJobHttpChange(
    [Required] string Id,
    [Required] ScheduledJobMode? Mode,
    [Required] ScheduledJobFrequency? Frequency);

public sealed record UpdateScheduledJobHttpRequest(
    [Required] long? ExpectedRevision,
    [Required] ScheduledJobMode? Mode,
    [Required] ScheduledJobFrequency? Frequency);
