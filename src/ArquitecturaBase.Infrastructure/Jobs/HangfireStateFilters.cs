using Hangfire.Common;
using Hangfire.Server;
using Hangfire.States;
using Hangfire.Storage;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Defensa en profundidad sobre <c>hangfire.state</c> (ADR 0039, H10): aunque un job se encole sin pasar por
/// <see cref="HangfireJobRunner"/>, ningún <see cref="FailedState"/> llega a PostgreSQL con el mensaje o la pila de terceros.
/// </summary>
internal sealed class SanitizedFailedStateFilter : JobFilterAttribute, IElectStateFilter, IServerExceptionFilter
{
    // Hangfire guarda también los estados atravesados durante la elección. Sanear antes del primer FailedState
    // evita que el historial o la razón de un reintento conserven el texto del proveedor.
    public void OnServerException(ServerExceptionContext context)
    {
        var failure = context.Exception is JobPerformanceException { InnerException: { } inner } ? inner : context.Exception;
        if (failure is not SanitizedJobException)
            throw SanitizedJobException.From(context.BackgroundJob.Job?.Type.Name ?? context.BackgroundJob.Id, failure);
    }

    public void OnStateElection(ElectStateContext context)
    {
        if (context.CandidateState is not FailedState failed)
        {
            return;
        }

        if (failed.Exception is not SanitizedJobException)
        {
            var jobId = context.BackgroundJob.Job?.Type.Name ?? context.BackgroundJob.Id;
            failed = new FailedState(SanitizedJobException.From(jobId, failed.Exception))
            {
                MaxLinesInStackTrace = 0,
                IncludeFileInfo = false,
            };
        }
        else
        {
            failed.MaxLinesInStackTrace = 0;
            failed.IncludeFileInfo = false;
        }

        context.CandidateState = failed;
    }
}

/// <summary>Fija el plazo de cada estado. Sólo la falla de Hangfire que agotó sus reintentos se vuelve final.</summary>
internal sealed class HangfireJobExpirationFilter(TimeSpan timeout) : JobFilterAttribute, IApplyStateFilter, IElectStateFilter
{
    public void OnStateElection(ElectStateContext context)
    {
        if (context.CandidateState is FailedState failed)
            context.CandidateState = new ExpiringSanitizedFailedState(failed);
    }

    private sealed class ExpiringSanitizedFailedState(FailedState inner) : IState
    {
        public string Name => FailedState.StateName;

        public string? Reason => inner.Reason;

        public bool IsFinal => true;

        public bool IgnoreJobLoadException => inner.IgnoreJobLoadException;

        public Dictionary<string, string> SerializeData() => inner.SerializeData();
    }

    public void OnStateApplied(ApplyStateContext context, IWriteOnlyTransaction transaction) =>
        context.JobExpirationTimeout = timeout;

    public void OnStateUnapplied(ApplyStateContext context, IWriteOnlyTransaction transaction) =>
        context.JobExpirationTimeout = timeout;
}
