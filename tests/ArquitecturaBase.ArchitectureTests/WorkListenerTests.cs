using System.Reflection;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace ArquitecturaBase.ArchitectureTests;

/// <summary>
/// ADR 0038: un worker declara los trabajos que lo despiertan y las tablas que procesa (<c>IWorkListener</c>), y cada tabla
/// declara en el modelo de EF los trabajos que avisa al guardarse (<c>NotifiesWork</c>). Las dos listas se cruzan: un worker
/// que espera un aviso que ninguna tabla da dormiría para siempre, y una tabla suya que no avisa nada de lo que escucha lo
/// dejaría sin enterarse del trabajo nuevo.
/// </summary>
public sealed class WorkListenerTests
{
    // Los tipos de Infrastructure son internos y van por nombre: si cambian, GetType lanza y la regla falla.
    private const string ListenerContract = "ArquitecturaBase.Infrastructure.Persistence.WorkNotices.IWorkListener";
    private const string NoticeDeclarations = "ArquitecturaBase.Infrastructure.Persistence.WorkNotices.WorkNotice";
    private const string NoticeAnnotationPrefix = "ArquitecturaBase:WorkNotice:";

    private static readonly Assembly Infrastructure = Assembly.Load("ArquitecturaBase.Infrastructure");

    [Fact]
    public void Each_work_a_worker_waits_for_is_notified_and_each_table_it_processes_notifies_it()
    {
        // Casos de control: el cruce ve un trabajo que ninguna tabla avisa y una tabla que no avisa nada de lo que su worker
        // escucha.
        Assert.Equal(
            [
                "Waiter processes ControlTable, which notifies none of its works",
                "Waiter waits for control.missing, which no table notifies",
            ],
            Violations(
                [new Listener("Waiter", ["control.missing", "control.ok"], [typeof(ControlTable)])],
                [new Notice(typeof(OtherControlTable), "control.ok")]));

        // Y la lectura del modelo ve lo que declara NotifiesWork: si cambiara el nombre de la anotación, la regla no vería nada.
        Assert.Equal([new Notice(typeof(ControlTable), "control.work")], Notices(ControlModel()));

        Assert.Empty(Violations(Listeners(), Notices(ProductionModel())));
    }

    private static string[] Violations(IReadOnlyCollection<Listener> listeners, IReadOnlyCollection<Notice> notices) =>
    [
        .. listeners
            .SelectMany(listener => listener.Works
                .Where(work => !notices.Any(notice => notice.Work == work))
                .Select(work => $"{listener.Name} waits for {work}, which no table notifies"))
            .Concat(listeners.SelectMany(listener => listener.Tables
                .Where(table => !notices.Any(notice => notice.Table == table && listener.Works.Contains(notice.Work)))
                .Select(table => $"{listener.Name} processes {table.Name}, which notifies none of its works")))
            .Order(StringComparer.Ordinal),
    ];

    /// <summary>Los workers de Infrastructure con lo que declaran: sus trabajos y sus tablas.</summary>
    private static Listener[] Listeners()
    {
        var contract = Infrastructure.GetType(ListenerContract, throwOnError: true)!;

        return
        [
            .. Infrastructure.GetTypes()
                .Where(type => type is { IsAbstract: false, IsInterface: false } && contract.IsAssignableFrom(type))
                .Select(type => new Listener(
                    type.FullName!,
                    (IReadOnlyCollection<string>)Declared(type, "Works"),
                    (IReadOnlyCollection<Type>)Declared(type, "Tables"))),
        ];
    }

    private static object Declared(Type worker, string name) =>
        worker.GetProperty(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null)
        ?? throw new InvalidOperationException($"{worker.FullName} does not declare {name}.");

    private static Notice[] Notices(IModel model) =>
    [
        .. model.GetEntityTypes().SelectMany(entity => entity.GetAnnotations()
            .Where(annotation => annotation.Name.StartsWith(NoticeAnnotationPrefix, StringComparison.Ordinal))
            .Select(annotation => new Notice(entity.ClrType, annotation.Name[NoticeAnnotationPrefix.Length..]))),
    ];

    private static IModel ProductionModel()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>();
        options.UseNpgsql();
        options.UseOpenIddict<Guid>();
        using var db = new ApplicationDbContext(options.Options);
        return db.GetService<IDesignTimeModel>().Model;
    }

    private static IModel ControlModel()
    {
        using var db = new ControlDbContext();
        return db.GetService<IDesignTimeModel>().Model;
    }

    private sealed record Listener(string Name, IReadOnlyCollection<string> Works, IReadOnlyCollection<Type> Tables);

    private sealed record Notice(Type Table, string Work);

    private sealed class ControlTable
    {
        public Guid Id { get; set; }

        public string State { get; set; } = string.Empty;
    }

    private sealed class OtherControlTable
    {
        public Guid Id { get; set; }
    }

    /// <summary>Un modelo con una tabla que avisa por NotifiesWork, llamado por reflexión porque es interno.</summary>
    private sealed class ControlDbContext : DbContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) => optionsBuilder.UseNpgsql();

        protected override void OnModelCreating(ModelBuilder modelBuilder) =>
            Infrastructure.GetType(NoticeDeclarations, throwOnError: true)!
                .GetMethod("NotifiesWork", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
                .MakeGenericMethod(typeof(ControlTable))
                .Invoke(null, [modelBuilder.Entity<ControlTable>(), "control.work", new[] { nameof(ControlTable.State) }]);
    }
}
