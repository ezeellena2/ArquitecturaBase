using Hangfire.Common;
using Hangfire.States;
using Hangfire.Storage;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Defensa en profundidad sobre <c>hangfire.state</c> (ADR 0039, H10): aunque un job se encole sin pasar por
/// <see cref="HangfireJobRunner"/>, ningún <see cref="FailedState"/> llega a PostgreSQL con el mensaje o la pila de terceros.
/// </summary>
internal sealed class SanitizedFailedStateFilter : JobFilterAttribute, IElectStateFilter
{
    public void OnStateElection(ElectStateContext context)
    {
        if (context.CandidateState is not FailedState failed)
        {
            return;
        }

        if (failed.Exception is not SanitizedJobException)
        {
            var jobId = context.BackgroundJob.Job?.Type.Name ?? context.BackgroundJob.Id;
            context.CandidateState = new FailedState(SanitizedJobException.From(jobId, failed.Exception))
            {
                MaxLinesInStackTrace = 0,
                IncludeFileInfo = false,
            };
            return;
        }

        failed.MaxLinesInStackTrace = 0;
        failed.IncludeFileInfo = false;
    }
}

/// <summary>
/// Fija <c>JobExpirationTimeout</c> por contenedor de DI sin mutar <c>GlobalConfiguration</c> ni <c>GlobalJobFilters</c> (H2, H10).
/// </summary>
internal sealed class HangfireJobExpirationFilter(TimeSpan timeout) : JobFilterAttribute, IApplyStateFilter
{
    public void OnStateApplied(ApplyStateContext context, IWriteOnlyTransaction transaction) =>
        context.JobExpirationTimeout = timeout;

    public void OnStateUnapplied(ApplyStateContext context, IWriteOnlyTransaction transaction) =>
        context.JobExpirationTimeout = timeout;
}
