using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Configurations;

// CP1-A and CM1 to CM6: a unique name per parent without telling case apart (also at the top, where the parent is null), at most one
// folder per system key and the subfolders go with their parent. Icon is the emoji (IW1-B); MenuIcon stays only for the previous
// version and its column goes away in the next deployment.
internal sealed class BusinessFormFolderConfiguration : IEntityTypeConfiguration<BusinessFormFolder>
{
    public void Configure(EntityTypeBuilder<BusinessFormFolder> builder)
    {
        builder.ToTable("FormFolders");
        builder.HasKey(folder => folder.Id);
        builder.Property(folder => folder.Name).HasMaxLength(BusinessFormFolder.NameMaxLength);
        builder.Property(folder => folder.NormalizedName).HasMaxLength(BusinessFormFolder.NameMaxLength);
        builder.Property(folder => folder.SystemKey).HasMaxLength(BusinessFormFolder.SystemKeyMaxLength);
        builder.Property(folder => folder.Icon).HasMaxLength(FormIcon.MaxLength);
        builder.Property(folder => folder.MenuIcon).HasMaxLength(BusinessFormFolder.MenuIconMaxLength);
        builder.Property(folder => folder.Revision).IsConcurrencyToken();
        builder.HasOne<BusinessFormFolder>().WithMany().HasForeignKey(folder => folder.ParentId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(folder => new { folder.ParentId, folder.NormalizedName }).IsUnique().AreNullsDistinct(false);
        builder.HasIndex(folder => folder.SystemKey).IsUnique().HasFilter("\"SystemKey\" IS NOT NULL");
    }
}
