using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Configurations;

/// <summary>Los comentarios del soporte para la persona, uno por comentario de Jira en cada pedido.</summary>
internal sealed class HelpdeskSupportCommentConfiguration : IEntityTypeConfiguration<HelpdeskSupportComment>
{
    public void Configure(EntityTypeBuilder<HelpdeskSupportComment> builder)
    {
        builder.ToTable("HelpdeskSupportComments");
        builder.HasKey(comment => comment.Id);
        // El id lo pone el dominio: un comentario nuevo que aparece en la colección de un pedido seguido se inserta.
        builder.Property(comment => comment.Id).ValueGeneratedNever();
        builder.Property(comment => comment.JiraCommentId).HasMaxLength(HelpdeskSupportComment.MaxJiraCommentIdLength);
        builder.Property(comment => comment.Text).HasMaxLength(HelpdeskSupportComment.MaxTextLength);
        builder.HasIndex(comment => new { comment.RequestId, comment.JiraCommentId }).IsUnique();
    }
}
