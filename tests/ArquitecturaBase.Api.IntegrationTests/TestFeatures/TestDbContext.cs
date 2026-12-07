using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.WorkNotices;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;

/// <summary>
/// El ApplicationDbContext de producción más la tabla de Widgets. Recibe las opciones de producción
/// (las registra AddInfrastructure), así los tests usan la misma configuración.
/// </summary>
public sealed class TestDbContext(DbContextOptions<ApplicationDbContext> options) : ApplicationDbContext(options)
{
    /// <summary>El trabajo que avisa un widget al crearse o cambiar de nombre (ADR 0038; lo prueba WorkNoticeTests).</summary>
    public const string WidgetWork = "tests.widgets";

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<Widget>(widget =>
        {
            widget.ToTable("widgets");
            widget.Property(w => w.Name).HasMaxLength(Widget.NameMaxLength);
            widget.NotifiesWork(WidgetWork, nameof(Widget.Name));
        });

        // Al final: la base aplica sus convenciones (por ejemplo, el filtro de soft delete) a todas las entidades.
        base.OnModelCreating(builder);
    }
}
