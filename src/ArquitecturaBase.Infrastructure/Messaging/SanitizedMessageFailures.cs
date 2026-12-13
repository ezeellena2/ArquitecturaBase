namespace ArquitecturaBase.Infrastructure.Messaging;

/// <summary>
/// La única guarda de las excepciones de los handlers de Wolverine (ADR 0039, H10; M4 de la revisión del 12/12): un middleware de
/// todas las cadenas cuyo <c>OnException</c> corre en el <c>catch</c> que Wolverine genera alrededor del handler, antes de los
/// reintentos y de la cola de errores. Relanza cualquier falla como <see cref="SanitizedMessageException"/>, con sólo su tipo, así
/// ni el log ni <c>wolverine_dead_letters</c> guardan el texto o la pila de un tercero, y un handler nuevo queda cubierto sin
/// hacer nada. Los servicios no sanean por su cuenta: así el tipo que queda es el real. La cancelación sigue de largo.
/// </summary>
public static class SanitizedMessageFailures
{
    // Wolverine lo vuelve el "when" del catch: la cancelación del apagado sigue como está.
    public static bool OnExceptionFilter(Exception exception) => exception is not OperationCanceledException;

    public static void OnException(Exception exception) => throw SanitizedMessageException.From(exception);
}
