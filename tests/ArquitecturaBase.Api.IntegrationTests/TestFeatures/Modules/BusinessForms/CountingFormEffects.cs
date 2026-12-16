using System.Collections.Concurrent;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;

internal sealed class CountingFormEffects : IFormActionEffectService
{
    internal ConcurrentQueue<Guid> Ids { get; } = new();

    public Task<FormActionOutcomeResponse> ExecuteAsync(FormActionWorkResponse work, CancellationToken cancellationToken)
    {
        Ids.Enqueue(work.RunId);
        return Task.FromResult(new FormActionOutcomeResponse(FormActionRunState.Completed));
    }
}
