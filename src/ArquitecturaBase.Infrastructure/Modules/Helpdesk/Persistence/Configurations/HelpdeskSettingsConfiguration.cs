using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Configurations;

/// <summary>
/// Configuración › Soporte (SO33): a table of one row. The primary key and CHECK guarantee it; the ranges live in Domain and the validator.
/// </summary>
internal sealed class HelpdeskSettingsConfiguration : IEntityTypeConfiguration<HelpdeskSettings>
{
    public void Configure(EntityTypeBuilder<HelpdeskSettings> builder)
    {
        builder.ToTable("HelpdeskSettings", table => table.HasCheckConstraint("CK_HelpdeskSettings_SingleRow",
            "\"Id\" = '" + HelpdeskSettings.SingletonIdValue + "'"));
        builder.HasKey(settings => settings.Id);
        builder.Property(settings => settings.Id).ValueGeneratedNever();
        builder.Property(settings => settings.Revision).IsConcurrencyToken();
    }
}
