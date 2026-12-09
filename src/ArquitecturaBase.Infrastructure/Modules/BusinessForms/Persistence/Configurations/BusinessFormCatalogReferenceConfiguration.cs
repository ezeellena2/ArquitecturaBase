using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Configurations;

internal sealed class BusinessFormCatalogReferenceConfiguration : IEntityTypeConfiguration<BusinessFormCatalogReference>
{
    public void Configure(EntityTypeBuilder<BusinessFormCatalogReference> builder)
    {
        builder.ToTable("BusinessFormCatalogReferences");
        builder.HasKey(value => value.Id);
        builder.HasOne<BusinessFormCatalog>().WithMany().HasForeignKey(value => value.CatalogId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(value => new { value.CatalogId, value.CountsAsActiveUsage });
        builder.HasIndex(value => new { value.CatalogId, value.CatalogFieldId }).HasFilter("\"CatalogFieldId\" IS NOT NULL");
        builder.HasIndex(value => new { value.TargetKind, value.TargetId });
        builder.HasIndex(value => new { value.CatalogId, value.ReferenceId });
        builder.HasIndex(value => value.ReferenceId).HasFilter("\"TargetKind\" = 0");
        builder.HasIndex(value => new { value.CatalogId, value.TargetKind, value.TargetId, value.ReferenceId, value.SubjectId },
            "UX_BusinessFormCatalogReferences_Dedup").IsUnique().AreNullsDistinct(false);
    }
}
