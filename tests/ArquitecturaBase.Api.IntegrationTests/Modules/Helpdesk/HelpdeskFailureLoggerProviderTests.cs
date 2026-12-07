using System.Collections;
using System.Diagnostics;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// El proveedor de logs de los pedidos «Sistema» (fase 6), sin Docker: toma sólo Error y Critical con la categoría, el EventId, el
/// tipo de la excepción, la ruta del estado, el código W3C y la hora, nunca el mensaje ni la excepción; ignora las categorías del
/// módulo y lo que se anota mientras se guarda una falla, y nunca lanza ni espera: con la cola llena, descarta lo nuevo.
/// </summary>
public sealed class HelpdeskFailureLoggerProviderTests
{
    private const string Handler = "ArquitecturaBase.Api.ErrorHandling.GlobalExceptionHandler";
    private static readonly DateTimeOffset Now = new(2026, 12, 5, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void An_error_leaves_its_category_event_exception_type_route_code_and_time_but_never_its_message()
    {
        var (queue, provider) = Provider();
        using var activity = new Activity("request").SetIdFormat(ActivityIdFormat.W3C).Start();

        provider.CreateLogger(Handler).Log(LogLevel.Error, new EventId(7, "LogUnhandledException"),
            new State(("Route", "api/forms/{id:guid}"), ("Email", "ana@example.com")),
            new InvalidOperationException("ana@example.com"), (_, _) => "Something about ana@example.com");

        Assert.True(queue.TryRead(out var failure));
        Assert.Equal(new HelpdeskFailure(Handler, 7, "LogUnhandledException", "System.InvalidOperationException", "api/forms/{id:guid}",
            activity.Id, Now.UtcDateTime), failure);
        Assert.False(queue.TryRead(out _));
    }

    [Fact]
    public void Without_an_activity_a_route_or_an_exception_they_stay_empty()
    {
        var (queue, provider) = Provider();

        provider.CreateLogger("Worker").Log(LogLevel.Critical, new EventId(3, "RoundFailed"), "plain text", null, (state, _) => state);

        Assert.True(queue.TryRead(out var failure));
        Assert.Equal(new HelpdeskFailure("Worker", 3, "RoundFailed", null, null, null, Now.UtcDateTime), failure);
    }

    [Theory]
    [InlineData(LogLevel.Critical, true)]
    [InlineData(LogLevel.Error, true)]
    [InlineData(LogLevel.Warning, false)]
    [InlineData(LogLevel.Information, false)]
    [InlineData(LogLevel.Debug, false)]
    public void Only_errors_and_critical_ones_are_taken(LogLevel level, bool taken)
    {
        var (queue, provider) = Provider();
        var logger = provider.CreateLogger("ArquitecturaBase.Infrastructure.Emails.EmailBackgroundService");

        logger.Log(level, new EventId(3, "SendFailed"), "state", null, (state, _) => state);

        Assert.Equal(taken, logger.IsEnabled(level));
        Assert.Equal(taken, queue.TryRead(out _));
    }

    [Theory]
    [InlineData("ArquitecturaBase.Infrastructure.Modules.Helpdesk.HelpdeskFailureBackgroundService", false)]
    [InlineData("ArquitecturaBase.Application.Modules.Helpdesk.Services.HelpdeskSystemRequestService", false)]
    [InlineData("ArquitecturaBase.Api.Modules.Helpdesk.Controllers.HelpdeskRequestsController", false)]
    [InlineData("ArquitecturaBase.Infrastructure.Modules.Helpdesk", false)]
    [InlineData("ArquitecturaBase.Infrastructure.Modules.HelpdeskReports.Worker", true)]
    [InlineData("ArquitecturaBase.Infrastructure.Emails.EmailBackgroundService", true)]
    public void The_module_categories_are_ignored_so_a_failure_saving_one_does_not_feed_back(string category, bool taken)
    {
        var (queue, provider) = Provider();
        var logger = provider.CreateLogger(category);
        var exception = new InvalidOperationException();

        logger.Log(LogLevel.Critical, new EventId(1, "Failed"), "state", exception, (state, _) => state);

        Assert.Equal(taken, logger.IsEnabled(LogLevel.Critical));
        Assert.Equal(taken, queue.TryRead(out _));
    }

    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore.Update", false)]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command", false)]
    [InlineData("Microsoft.EntityFrameworkCore.Query", false)]
    [InlineData("Microsoft.EntityFrameworkCore", false)]
    [InlineData("Npgsql.Command", false)]
    [InlineData("Npgsql", false)]
    [InlineData("Microsoft.EntityFrameworkCoreExtensions.Worker", true)]
    [InlineData("Microsoft.AspNetCore.Server.Kestrel", true)]
    public void EF_Core_and_Npgsql_are_ignored_because_whoever_handles_a_database_failure_logs_it_with_its_place(string category, bool taken)
    {
        var (queue, provider) = Provider();
        var logger = provider.CreateLogger(category);

        logger.Log(LogLevel.Error, new EventId(10000, "SaveChangesFailed"), "state", new InvalidOperationException(), (state, _) => state);

        Assert.Equal(taken, logger.IsEnabled(LogLevel.Error));
        Assert.Equal(taken, queue.TryRead(out _));
    }

    [Theory]
    [InlineData("Wolverine.Runtime.WolverineRuntime", false)]
    [InlineData("Wolverine.RDBMS.DurabilityAgent", false)]
    [InlineData("Wolverine", false)]
    [InlineData("JasperFx.CodeGeneration", false)]
    [InlineData("Hangfire.Server.Worker", false)]
    [InlineData("Hangfire", false)]
    [InlineData("WolverineCompanion.Worker", true)]
    [InlineData("ArquitecturaBase.Infrastructure.Messaging.MessageOutbox", true)]
    public void Wolverine_and_Hangfire_are_ignored_so_a_failed_dispatch_does_not_feed_back(string category, bool taken)
    {
        var (queue, provider) = Provider();
        var logger = provider.CreateLogger(category);

        logger.Log(LogLevel.Error, new EventId(10000, "HandlerFailed"), "state", new InvalidOperationException(), (state, _) => state);

        Assert.Equal(taken, logger.IsEnabled(LogLevel.Error));
        Assert.Equal(taken, queue.TryRead(out _));
    }

    [Fact]
    public async Task What_is_logged_while_a_failure_is_recorded_is_ignored_only_in_that_flow()
    {
        var (queue, provider) = Provider();
        var logger = provider.CreateLogger("ArquitecturaBase.Infrastructure.Emails.EmailBackgroundService");
        var exception = new TimeoutException();

        await RecordingAsync(queue, () => logger.Log(LogLevel.Error, new EventId(3, "SendFailed"), "state", exception, (state, _) => state));
        Assert.False(queue.TryRead(out _));

        logger.Log(LogLevel.Error, new EventId(3, "SendFailed"), "state", exception, (state, _) => state);
        Assert.True(queue.TryRead(out _));
    }

    [Fact]
    public void A_full_queue_discards_the_new_ones_without_throwing_or_waiting()
    {
        var (queue, provider) = Provider();
        var logger = provider.CreateLogger("Worker");

        for (var eventId = 0; eventId < HelpdeskFailureQueue.Capacity + 10; eventId++)
        {
            logger.Log(LogLevel.Error, new EventId(eventId, "Failed"), "state", null, (state, _) => state);
        }

        var read = 0;
        while (queue.TryRead(out var failure))
        {
            Assert.Equal(read++, failure.EventId);
        }

        Assert.Equal(HelpdeskFailureQueue.Capacity, read);
    }

    [Fact]
    public void A_failure_while_taking_the_log_never_reaches_whoever_writes_it()
    {
        var (queue, provider) = Provider();

        provider.CreateLogger("Worker").Log(LogLevel.Error, new EventId(1, "Failed"), new ThrowingState(), null, (_, _) => "");

        Assert.False(queue.TryRead(out _));
    }

    private static (HelpdeskFailureQueue Queue, HelpdeskFailureLoggerProvider Provider) Provider()
    {
        var queue = new HelpdeskFailureQueue();
        return (queue, new HelpdeskFailureLoggerProvider(queue, new FakeTimeProvider(Now)));
    }

    // As the worker does: the flag stays in this flow and does not reach the caller.
    private static async Task RecordingAsync(HelpdeskFailureQueue queue, Action log)
    {
        queue.IgnoreCurrentFlow();
        await Task.Yield();
        log();
    }

    private sealed class State(params (string Key, object? Value)[] values) : IReadOnlyList<KeyValuePair<string, object?>>
    {
        private readonly KeyValuePair<string, object?>[] pairs = [.. values.Select(value => new KeyValuePair<string, object?>(value.Key, value.Value))];

        public KeyValuePair<string, object?> this[int index] => pairs[index];

        public int Count => pairs.Length;

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => ((IEnumerable<KeyValuePair<string, object?>>)pairs).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ThrowingState : IReadOnlyList<KeyValuePair<string, object?>>
    {
        public KeyValuePair<string, object?> this[int index] => throw new InvalidOperationException();

        public int Count => throw new InvalidOperationException();

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => throw new InvalidOperationException();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
