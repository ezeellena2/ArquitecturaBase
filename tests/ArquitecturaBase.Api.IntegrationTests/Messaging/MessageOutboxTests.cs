using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Wolverine.RDBMS;
using Wolverine.Runtime;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

/// <summary>
/// ADR 0039 contra PostgreSQL de verdad: un mensaje publicado en una unidad de trabajo sale en el acto cuando confirma, y no
/// sale si no confirma, aunque el mismo scope abra otra unidad de trabajo. Si la app se cae entre el commit y la liberación,
/// lo retoma al arrancar. Publicar fuera de una unidad de trabajo es un error.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class MessageOutboxTests(ApiFactory factory)
{
    // Muy por debajo de la revisión de cada 30 s: lo confirmado tiene que salir en el acto, no en la revisión.
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);

    // El primer repaso de Wolverine después de arrancar llega antes de los 5 s; la revisión de cada 30 s también sirve.
    private static readonly TimeSpan Recovery = TimeSpan.FromSeconds(45);

    private static readonly TimeSpan Silence = TimeSpan.FromSeconds(1);

    private static readonly Error BusinessFailure = Error.Failure("Tests.Messaging.Failed", "A business rule failed.");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private WidgetTouchedProbe Probe => factory.Services.GetRequiredService<WidgetTouchedProbe>();

    [Fact]
    public async Task A_message_published_in_a_committed_unit_of_work_is_handled_right_away()
    {
        var widget = new Widget($"n{Guid.NewGuid():N}");

        var result = await RunAsync((db, outbox, _) =>
        {
            db.Set<Widget>().Add(widget);
            outbox.Publish(new WidgetTouched(widget.Id));
            return Task.FromResult(Result.Success());
        });

        Assert.True(result.IsSuccess);
        Assert.True(await Probe.WaitAsync(widget.Id, Promptly, Ct));
    }

    [Fact]
    public async Task A_message_published_in_a_unit_of_work_that_does_not_commit_is_not_handled()
    {
        var discarded = Guid.NewGuid();
        var released = Guid.NewGuid();

        var failed = await RunAsync((_, outbox, _) => PublishAsync(outbox, discarded, Result.Failure(BusinessFailure)));
        await RunAsync((_, outbox, _) => PublishAsync(outbox, released, Result.Success()));

        Assert.True(failed.IsFailure);
        Assert.True(await Probe.WaitAsync(released, Promptly, Ct));
        Assert.False(await Probe.WaitAsync(discarded, Silence, Ct));
    }

    [Fact]
    public async Task Two_units_of_work_in_one_scope_release_both_messages_right_away()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        await using var scope = factory.Services.CreateAsyncScope();
        await RunAsync(scope, (_, outbox, _) => PublishAsync(outbox, first, Result.Success()));
        await RunAsync(scope, (_, outbox, _) => PublishAsync(outbox, second, Result.Success()));

        Assert.True(await Probe.WaitAsync(first, Promptly, Ct));
        Assert.True(await Probe.WaitAsync(second, Promptly, Ct));
    }

    [Fact]
    public async Task A_unit_of_work_that_does_not_commit_does_not_leak_its_message_into_the_next_one_in_the_scope()
    {
        var discarded = Guid.NewGuid();
        var released = Guid.NewGuid();

        await using var scope = factory.Services.CreateAsyncScope();
        var failed = await RunAsync(scope, (_, outbox, _) => PublishAsync(outbox, discarded, Result.Failure(BusinessFailure)));
        await RunAsync(scope, (_, outbox, _) => PublishAsync(outbox, released, Result.Success()));

        Assert.True(failed.IsFailure);
        Assert.True(await Probe.WaitAsync(released, Promptly, Ct));
        Assert.False(await Probe.WaitAsync(discarded, Silence, Ct));
    }

    [Fact]
    public async Task A_unit_of_work_that_throws_does_not_release_its_message()
    {
        var discarded = Guid.NewGuid();
        var released = Guid.NewGuid();

        await using var scope = factory.Services.CreateAsyncScope();
        await Assert.ThrowsAsync<InvalidOperationException>(() => RunAsync(scope, (_, outbox, _) =>
        {
            outbox.Publish(new WidgetTouched(discarded));
            throw new InvalidOperationException("The use case broke after publishing.");
        }));
        await RunAsync(scope, (_, outbox, _) => PublishAsync(outbox, released, Result.Success()));

        Assert.True(await Probe.WaitAsync(released, Promptly, Ct));
        Assert.False(await Probe.WaitAsync(discarded, Silence, Ct));
    }

    [Fact]
    public async Task A_message_saved_but_not_released_before_a_crash_is_handled_after_a_restart()
    {
        var stranded = Guid.NewGuid();

        // La app se cae entre el commit y la liberación: el mensaje quedó guardado con el caso de uso y nunca pasó a su cola.
        // Se arma con Wolverine directo porque la unidad de trabajo siempre libera; abrir la transacción acá es la caída.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var runtime = scope.ServiceProvider.GetRequiredService<IWolverineRuntime>();
            var messages = new MessageContext(runtime);
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            await messages.EnlistInOutboxAsync(
                new DatabaseEnvelopeTransaction((IMessageDatabase)runtime.Storage, transaction.GetDbTransaction()));
            await messages.PublishAsync(new WidgetTouched(stranded));
            await transaction.CommitAsync(Ct);
        }

        // Al arrancar de nuevo, Wolverine (modo Solo) suelta lo que estaba a su nombre y lo retoma; cualquiera de los dos
        // hosts puede tomarlo.
        await using var restarted = factory.WithWebHostBuilder(_ => { });
        var restartedProbe = restarted.Services.GetRequiredService<WidgetTouchedProbe>();

        var handled = await Task.WhenAny(
            Probe.WaitAsync(stranded, Recovery, Ct),
            restartedProbe.WaitAsync(stranded, Recovery, Ct));

        Assert.True(await handled);
    }

    // ADR 0039 (MW2c): lo programado se guarda con el caso de uso para su hora y no sale antes; lo suelta la revisión de Wolverine.
    // Si la unidad de trabajo no confirma, no queda nada programado.
    [Fact]
    public async Task A_message_scheduled_in_a_committed_unit_of_work_is_saved_for_its_time_and_not_handled_before()
    {
        var kept = Guid.NewGuid();
        var discarded = Guid.NewGuid();
        var at = TimeProvider.System.GetUtcNow().AddHours(1);
        var before = await ScheduledWidgetsAsync();

        await RunAsync((_, outbox, _) =>
        {
            outbox.Schedule(new WidgetTouched(discarded), at);
            return Task.FromResult(Result.Failure(BusinessFailure));
        });
        await RunAsync((_, outbox, _) =>
        {
            outbox.Schedule(new WidgetTouched(kept), at);
            return Task.FromResult(Result.Success());
        });

        Assert.False(await Probe.WaitAsync(kept, Silence, Ct));
        var scheduled = Assert.Single((await ScheduledWidgetsAsync()).Except(before));
        Assert.True(Math.Abs((scheduled - at).TotalSeconds) < 1);
    }

    [Fact]
    public async Task Publishing_outside_a_unit_of_work_is_an_error()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IMessageOutbox>();

        Assert.Throws<InvalidOperationException>(() => outbox.Publish(new WidgetTouched(Guid.NewGuid())));
    }

    // Las filas programadas de WidgetTouched en el almacén de Wolverine, con su hora.
    private async Task<IReadOnlyList<DateTimeOffset>> ScheduledWidgetsAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database
            .SqlQueryRaw<DateTimeOffset>("""
                SELECT execution_time AS "Value" FROM wolverine.wolverine_incoming_envelopes
                WHERE status = 'Scheduled' AND message_type LIKE '%WidgetTouched%'
                """)
            .ToListAsync(Ct);
    }

    private static Task<Result> PublishAsync(IMessageOutbox outbox, Guid widgetId, Result result)
    {
        outbox.Publish(new WidgetTouched(widgetId));
        return Task.FromResult(result);
    }

    private async Task<Result> RunAsync(Func<ApplicationDbContext, IMessageOutbox, CancellationToken, Task<Result>> work)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await RunAsync(scope, work);
    }

    private static Task<Result> RunAsync(
        AsyncServiceScope scope,
        Func<ApplicationDbContext, IMessageOutbox, CancellationToken, Task<Result>> work)
    {
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<ApplicationDbContext>();
        var outbox = services.GetRequiredService<IMessageOutbox>();

        return services.GetRequiredService<IUnitOfWork>()
            .ExecuteInTransactionAsync(ct => work(db, outbox, ct), CommitPolicy.OnSuccess, Ct);
    }
}
