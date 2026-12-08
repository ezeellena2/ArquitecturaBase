namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// ADR 0039 (H10): Hangfire persiste <c>ExceptionMessage</c> y <c>ExceptionDetails</c> en claro dentro de <c>hangfire.state</c>.
/// Esta excepción conserva sólo el identificador del job y el nombre corto del tipo que falló, sin texto ni excepción interna.
/// </summary>
public sealed class SanitizedJobException : Exception
{
    public SanitizedJobException()
        : base("Background job failed.")
    {
    }

    public SanitizedJobException(string message)
        : base(message)
    {
    }

    public SanitizedJobException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public string ExceptionType { get; init; } = nameof(Exception);

    public static SanitizedJobException From(string jobId, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is SanitizedJobException already)
        {
            return already;
        }

        var exceptionType = exception.GetType().Name;
        return new SanitizedJobException($"Job '{jobId}' failed with {exceptionType}.")
        {
            ExceptionType = exceptionType,
        };
    }
}
