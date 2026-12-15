using ArquitecturaBase.Api.Authorization;
using ArquitecturaBase.Api.Contracts.Settings;
using ArquitecturaBase.Api.ErrorHandling;
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Settings;
using Microsoft.AspNetCore.Mvc;

namespace ArquitecturaBase.Api.Controllers;

[ApiController]
[Route("api/settings/jobs")]
[Tags("Settings")]
[HasPermission(Permissions.Settings.Manage)]
public sealed class ScheduledJobsSettingsController(IScheduledJobsSettingsService service) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<ScheduledJobsSettingsResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) =>
        (await service.GetAsync(cancellationToken)).ToActionResult(this);

    [HttpPut]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update([FromBody] UpdateScheduledJobsHttpRequest request, CancellationToken cancellationToken)
    {
        if (request.Changes.Any(change => change is null))
            return Result.Failure(SettingsErrors.JobScheduleInvalid).ToActionResult(this);

        var changes = request.Changes.Select(change =>
            new ScheduledJobChange(change!.Id, new ScheduledJobPolicy(change.Mode!.Value, change.Frequency!.Value))).ToArray();
        return (await service.UpdateAsync(new(request.ExpectedRevision!.Value, changes), cancellationToken)).ToActionResult(this);
    }

    [HttpGet("{jobId}")]
    [ProducesResponseType<ScheduledJobSettingsResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetJob(string jobId, CancellationToken cancellationToken) =>
        (await service.GetJobAsync(jobId, cancellationToken)).ToActionResult(this);

    [HttpPut("{jobId}")]
    [ProducesResponseType<ScheduledJobSettingsResponse>(StatusCodes.Status200OK)]
    [ProducesProblem(StatusCodes.Status400BadRequest)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateJob(string jobId, [FromBody] UpdateScheduledJobHttpRequest request, CancellationToken cancellationToken)
    {
        var change = new ScheduledJobChange(jobId, new ScheduledJobPolicy(request.Mode!.Value, request.Frequency!.Value));
        var result = await service.UpdateAsync(new(request.ExpectedRevision!.Value, [change]), cancellationToken);
        return result.IsFailure ? result.ToActionResult(this) : (await service.GetJobAsync(jobId, cancellationToken)).ToActionResult(this);
    }

    [HttpPost("{jobId}/run")]
    [ProducesResponseType(StatusCodes.Status202Accepted)]
    [ProducesProblem(StatusCodes.Status404NotFound)]
    [ProducesProblem(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Run(string jobId, CancellationToken cancellationToken) =>
        (await service.RunAsync(jobId, cancellationToken)).ToAcceptedResult(this);
}
