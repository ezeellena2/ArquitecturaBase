using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Configurations;

internal sealed class BusinessFormVersionConfiguration : IEntityTypeConfiguration<BusinessFormVersion>
{
    public void Configure(EntityTypeBuilder<BusinessFormVersion> builder)
    {
        builder.ToTable("BusinessFormVersions", table => table.HasCheckConstraint("CK_BusinessFormVersions_ChannelModes",
            "\"ChannelModes\" IS NULL OR \"ChannelModes\" BETWEEN 1 AND 3"));
        builder.HasKey(x => x.Id);
        builder.HasAlternateKey(x => new { x.DefinitionId, x.Id });
        builder.HasIndex(x => new { x.DefinitionId, x.Number }).IsUnique();
        builder.Property(x => x.ContentHash).HasMaxLength(64);
        builder.Property(x => x.SchemaJson).HasColumnType("jsonb");
        builder.Property(x => x.NameJson).HasColumnType("jsonb");
        builder.Property(x => x.SubmitLabelJson).HasColumnType("jsonb");
        builder.Property(x => x.Culture).HasMaxLength(2);
        builder.Property(x => x.PublishedCultures).HasColumnType("text[]");
        // CC-D1: null is a version sealed before the channel modes (FormChannelModes), read from AppOnly.
        builder.Property(x => x.SealedChannelModes).HasColumnName("ChannelModes");
        // DOC1: the reading of documents sealed at acceptance, null for a version that does not read documents.
        builder.Property(x => x.DocumentReadingJson).HasColumnType("jsonb");
        builder.Property<string>("DisplayNameEs").HasMaxLength(120)
            .HasComputedColumnSql("\"NameJson\" ->> 'es'", stored: true);
        builder.Property<string>("DisplayNameEn").HasMaxLength(120)
            .HasComputedColumnSql("\"NameJson\" ->> 'en'", stored: true);
        builder.HasOne<BusinessFormDefinition>().WithMany().HasForeignKey(x => x.DefinitionId).OnDelete(DeleteBehavior.Restrict);
    }
}
