using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// Una falla que la app anotó como error (fase 6, JT64), como la arma el servidor para el pedido «Sistema»: la huella que la
/// identifica (estable y distinta por categoría, EventId, tipo y ruta), dónde pasó y su tipo.
/// </summary>
public sealed class HelpdeskFailureTests
{
    private const string Category = "ArquitecturaBase.Api.ErrorHandling.GlobalExceptionHandler";
    private const string TraceId = "00-0af7651916cd43dd8448eb211c80319c-b7ad6b7169203331-01";
    private static readonly DateTime Now = new(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void The_fingerprint_is_stable_in_hex_and_ignores_the_code_and_the_time()
    {
        var failure = Failure();

        Assert.Equal(failure.Fingerprint, (failure with { TraceId = null, OccurredAtUtc = Now.AddDays(3) }).Fingerprint);
        Assert.Equal(failure.Fingerprint, Failure().Fingerprint);
        Assert.Matches("^[0-9a-f]{64}$", failure.Fingerprint);
        Assert.Equal(HelpdeskRequest.MaxFailureFingerprintLength, failure.Fingerprint.Length);
    }

    [Fact]
    public void The_fingerprint_changes_with_the_category_the_event_id_the_type_and_the_route()
    {
        string[] fingerprints =
        [
            Failure().Fingerprint,
            Failure(category: "ArquitecturaBase.Infrastructure.Emails.EmailBackgroundService").Fingerprint,
            Failure(eventId: 8).Fingerprint,
            Failure(exceptionType: "System.TimeoutException").Fingerprint,
            Failure(exceptionType: null).Fingerprint,
            Failure(route: "api/roles").Fingerprint,
            Failure(route: null).Fingerprint,
        ];

        Assert.Equal(fingerprints.Length, fingerprints.Distinct().Count());
    }

    [Fact]
    public void Where_is_the_route_or_else_the_last_segment_of_the_category()
    {
        Assert.Equal("api/forms/{id:guid}", Failure().Place);
        Assert.Equal("EmailBackgroundService", Failure(category: "ArquitecturaBase.Infrastructure.Emails.EmailBackgroundService", route: null).Place);
        Assert.Equal("GlobalExceptionHandler", Failure(route: " ").Place);
        Assert.Equal("Worker", Failure(category: "Worker", route: null).Place);
    }

    [Fact]
    public void The_type_is_the_exception_or_else_the_name_of_the_event_or_else_its_number()
    {
        Assert.Equal("System.InvalidOperationException", Failure().FailureType);
        Assert.Equal("LogUnhandledException", Failure(exceptionType: null).FailureType);
        Assert.Equal("Evento 7", Failure(exceptionType: null, eventName: null).FailureType);
        Assert.Equal("Evento 7", Failure(exceptionType: null, eventName: "").FailureType);
    }

    private static HelpdeskFailure Failure(string category = Category, int eventId = 7, string? eventName = "LogUnhandledException",
        string? exceptionType = "System.InvalidOperationException", string? route = "api/forms/{id:guid}") =>
        new(category, eventId, eventName, exceptionType, route, TraceId, Now);
}
