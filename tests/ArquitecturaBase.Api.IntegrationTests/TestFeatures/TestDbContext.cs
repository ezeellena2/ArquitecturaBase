using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;

/// <summary>
/// El ApplicationDbContext de producción más la tabla de Widgets. Recibe las opciones de producción
/// (las registra AddInfrastructure), así los tests usan la misma configuración. EnsureCreated no cuenta las tablas de
/// Wolverine (<see cref="WolverineAwareDatabaseCreator"/>).
/// </summary>
public sealed class TestDbContext(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
{
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        ArgumentNullException.ThrowIfNull(optionsBuilder);
        optionsBuilder.ReplaceService<IRelationalDatabaseCreator, WolverineAwareDatabaseCreator>();
        optionsBuilder.AddInterceptors(Support.SqlCommandCounterInterceptor.Instance);
        base.OnConfiguring(optionsBuilder);
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Widget>(widget =>
        {
            widget.ToTable("widgets");
            widget.Property(w => w.Name).HasMaxLength(Widget.NameMaxLength);
        });

        // Al final: la base aplica sus convenciones (por ejemplo, el filtro de soft delete) a todas las entidades.
        base.OnModelCreating(builder);
    }
}
