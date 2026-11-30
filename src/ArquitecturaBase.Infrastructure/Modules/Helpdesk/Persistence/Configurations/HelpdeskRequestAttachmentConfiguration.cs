using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Configurations;

/// <summary>Las capturas de un pedido, una por orden; el archivo privado no se borra mientras el pedido lo use.</summary>
internal sealed class HelpdeskRequestAttachmentConfiguration : IEntityTypeConfiguration<HelpdeskRequestAttachment>
{
    public void Configure(EntityTypeBuilder<HelpdeskRequestAttachment> builder)
    {
        builder.ToTable("HelpdeskRequestAttachments", table => table.HasCheckConstraint(
            "CK_HelpdeskRequestAttachments_Position", $"\"Position\" >= 0 AND \"Position\" < {HelpdeskRequest.MaxAttachments}"));
        builder.HasKey(attachment => attachment.Id);
        builder.HasIndex(attachment => new { attachment.RequestId, attachment.Position }).IsUnique();
        builder.HasIndex(attachment => attachment.StoredFileId);
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(attachment => attachment.StoredFileId).OnDelete(DeleteBehavior.Restrict);
    }
}
