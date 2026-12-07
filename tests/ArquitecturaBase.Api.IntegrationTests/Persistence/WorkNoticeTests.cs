using System.Data.Common;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.WorkNotices;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Persistence;

/// <summary>
/// ADR 0038 contra PostgreSQL de verdad. Guardar trabajo avisa en la misma transacción, y el aviso llega sólo si confirma.
/// Cambiar algo que el worker no mira no avisa. Una conexión que escucha y se corta vuelve a escuchar y despierta a todos,
/// porque mientras tanto se pudo perder un aviso. Los widgets avisan <see cref="TestDbContext.WidgetWork"/> cuando se crean o
/// cambian de nombre.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WorkNoticeTests(ApiFactory factory)
{
    /// <summary>Una FK diferida que no se cumple: el INSERT pasa y el COMMIT falla, después del aviso.</summary>
    private const string DeferredForeignKeyViolation = """
        CREATE TEMP TABLE notice_parent (id integer PRIMARY KEY) ON COMMIT DROP;
        CREATE TEMP TABLE notice_child (parent_id integer REFERENCES notice_parent DEFERRABLE INITIALLY DEFERRED) ON COMMIT DROP;
        INSERT INTO notice_child VALUES (1);
        """;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private WorkWakeUps WakeUps => factory.Services.GetRequiredService<WorkWakeUps>();

    [Fact]
    public async Task Work_saved_in_a_committed_unit_of_work_wakes_its_worker()
    {
        using var wakeUp = await ListenAsync();

        await SaveAsync(db => db.Set<Widget>().Add(new Widget(NewName())));

        Assert.True(await wakeUp.WaitAsync(Patience, TimeProvider.System, Ct));
    }

    [Fact]
    public async Task Work_saved_in_a_unit_of_work_that_does_not_commit_wakes_nobody()
    {
        using var wakeUp = await ListenAsync();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            // El widget se guarda, y avisa, dentro de la transacción; el COMMIT falla por la FK diferida.
            await Assert.ThrowsAnyAsync<DbException>(() => unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                db.Set<Widget>().Add(new Widget(NewName()));
                await db.SaveChangesAsync(ct);
                await db.Database.ExecuteSqlRawAsync(DeferredForeignKeyViolation, ct);
                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct));
        }

        await SettledAsync();

        Assert.False(await wakeUp.WaitAsync(TimeSpan.Zero, TimeProvider.System, Ct));
    }

    [Fact]
    public async Task A_save_that_fails_and_is_left_behind_wakes_nobody()
    {
        using var wakeUp = await ListenAsync();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

            var result = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                // Un nombre más largo que la columna: el guardado falla, EF vuelve a su savepoint y el caso de uso sigue y
                // confirma sin ese widget. El aviso juntado para el guardado que falló no sale con el que sigue.
                var tooLong = db.Set<Widget>().Add(new Widget(new string('x', Widget.NameMaxLength + 1)));
                await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync(ct));
                tooLong.State = EntityState.Detached;
                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct);

            Assert.True(result.IsSuccess);
        }

        await SettledAsync();

        Assert.False(await wakeUp.WaitAsync(TimeSpan.Zero, TimeProvider.System, Ct));
    }

    [Fact]
    public async Task A_change_its_worker_watches_wakes_it()
    {
        var widget = new Widget(NewName());
        await SaveAsync(db => db.Set<Widget>().Add(widget));
        using var wakeUp = await ListenAsync();

        await SaveAsync(async db => (await db.Set<Widget>().SingleAsync(saved => saved.Id == widget.Id, Ct)).Rename(NewName()));

        Assert.True(await wakeUp.WaitAsync(Patience, TimeProvider.System, Ct));
    }

    [Fact]
    public async Task A_change_its_worker_does_not_watch_wakes_nobody()
    {
        var widget = new Widget(NewName());
        await SaveAsync(db => db.Set<Widget>().Add(widget));
        using var wakeUp = await ListenAsync();

        // Una columna que el worker no mira, como el latido de una reserva: el nombre no cambia.
        await SaveAsync(async db => db.Entry(await db.Set<Widget>().SingleAsync(saved => saved.Id == widget.Id, Ct))
            .Property(saved => saved.CreatedBy).CurrentValue = Guid.NewGuid());
        await SettledAsync();

        Assert.False(await wakeUp.WaitAsync(TimeSpan.Zero, TimeProvider.System, Ct));
    }

    [Fact]
    public async Task A_dropped_listening_connection_listens_again_and_wakes_every_worker()
    {
        using var wakeUp = await ListenAsync();

        await factory.ExecuteDbContextAsync(db => db.Database.ExecuteSqlRawAsync(
            "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE application_name = {0}",
            [WorkNoticeListener.ApplicationName], Ct));

        Assert.True(await wakeUp.WaitAsync(Patience, TimeProvider.System, Ct));
        await SettledAsync();
    }

    /// <summary>
    /// Escucha el trabajo de los widgets desde ahora: espera a que lleguen los avisos de lo que confirmaron los tests
    /// anteriores y los descarta.
    /// </summary>
    private async Task<WorkWakeUp> ListenAsync()
    {
        var wakeUp = WakeUps.Listen([TestDbContext.WidgetWork]);
        await SettledAsync();
        await wakeUp.WaitAsync(TimeSpan.Zero, TimeProvider.System, Ct);
        return wakeUp;
    }

    /// <summary>
    /// Hasta que llega un aviso de prueba que se confirma ahora. PostgreSQL entrega los avisos en el orden en que confirman las
    /// transacciones: cuando llega, ya llegó todo lo confirmado antes, y lo que no confirmó no va a llegar. También dice que la
    /// conexión está escuchando.
    /// </summary>
    private async Task SettledAsync()
    {
        var probe = $"tests.probe:{Guid.NewGuid():N}";
        using var wakeUp = WakeUps.Listen([probe]);
        var deadline = TimeProvider.System.GetUtcNow() + Patience;
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            await factory.ExecuteDbContextAsync(db => db.Database.ExecuteSqlRawAsync(
                "SELECT pg_notify({0}, {1})", [WorkNotice.Channel, probe], Ct));
            if (await wakeUp.WaitAsync(TimeSpan.FromMilliseconds(250), TimeProvider.System, Ct))
            {
                return;
            }
        }

        Assert.Fail("The work notice listener never listened.");
    }

    private Task SaveAsync(Action<ApplicationDbContext> change) => SaveAsync(db =>
    {
        change(db);
        return Task.CompletedTask;
    });

    private async Task SaveAsync(Func<ApplicationDbContext, Task> change)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();

        var result = await unitOfWork.ExecuteInTransactionAsync(async _ =>
        {
            await change(db);
            return Result.Success();
        }, CommitPolicy.OnSuccess, Ct);

        Assert.True(result.IsSuccess);
    }

    private static string NewName() => $"n{Guid.NewGuid():N}";
}
