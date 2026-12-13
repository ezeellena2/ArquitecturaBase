namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// La falla de un handler de Wolverine sin el texto ni la pila de la original (ADR 0039, H10): sólo el nombre corto de su tipo.
/// Wolverine la registra y, agotados los reintentos, la guarda en <c>wolverine_dead_letters</c> en claro.
/// </summary>
public sealed class SanitizedMessageException : Exception
{
    public SanitizedMessageException()
        : base("Message handling failed.")
    {
    }

    public SanitizedMessageException(string message)
        : base(message)
    {
    }

    public SanitizedMessageException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public string ExceptionType { get; init; } = nameof(Exception);

    public static SanitizedMessageException From(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        if (exception is SanitizedMessageException already)
        {
            return already;
        }

        var exceptionType = exception.GetType().Name;
        return new SanitizedMessageException($"Message handling failed with {exceptionType}.")
        {
            ExceptionType = exceptionType,
        };
    }
}
