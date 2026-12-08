namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// Ejecuta una vuelta de un job por reloj y traduce cualquier falla no cancelada a <see cref="SanitizedJobException"/> para que
/// ni los logs ni <c>hangfire.state</c> guarden mensajes crudos de terceros (ADR 0039, H10).
/// </summary>
internal static class HangfireJobRunner
{
    public static async Task RunAsync(
        string jobId,
        Func<CancellationToken, Task> work,
        Action<string>? onFailure,
        CancellationToken cancellationToken)
    {
        try
        {
            await work(cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            var sanitized = SanitizedJobException.From(jobId, exception);
            onFailure?.Invoke(sanitized.ExceptionType);
            throw sanitized;
        }
    }
}
