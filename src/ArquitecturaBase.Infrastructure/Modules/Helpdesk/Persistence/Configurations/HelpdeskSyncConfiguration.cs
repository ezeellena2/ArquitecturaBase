using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Configurations;

/// <summary>La consulta a Jira de la instalación: una sola fila, sembrada por la migración, que la consulta toma.</summary>
internal sealed class HelpdeskSyncConfiguration : IEntityTypeConfiguration<HelpdeskSync>
{
    public void Configure(EntityTypeBuilder<HelpdeskSync> builder)
    {
        builder.ToTable("HelpdeskSyncs");
        builder.HasKey(sync => sync.Id);
        builder.Property(sync => sync.SyncRevision).HasDefaultValue(0L);
        builder.HasData(new { Id = HelpdeskSync.SingletonId, LastQueryFailed = false });
    }
}
