using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Configurations;

/// <summary>
/// Las respuestas de quien pidió, que son su propia cola de envío como el pedido: el detalle las lee por pedido y fecha, y
/// el worker por estado y próxima vuelta. Se borran con el pedido.
/// </summary>
internal sealed class HelpdeskReplyConfiguration : IEntityTypeConfiguration<HelpdeskReply>
{
    public void Configure(EntityTypeBuilder<HelpdeskReply> builder)
    {
        builder.ToTable("HelpdeskReplies");
        builder.HasKey(reply => reply.Id);
        builder.Property(reply => reply.State).HasConversion<string>().HasMaxLength(20);
        builder.Property(reply => reply.TicketKey).HasMaxLength(HelpdeskRequest.MaxTicketKeyLength);
        builder.Property(reply => reply.AuthorName).HasMaxLength(HelpdeskRequest.MaxRequesterNameLength);
        builder.Property(reply => reply.Text).HasMaxLength(HelpdeskReply.MaxTextLength);
        builder.Property(reply => reply.CommentId).HasMaxLength(HelpdeskSupportComment.MaxJiraCommentIdLength);
        builder.Ignore(reply => reply.CommentMarker);

        builder.HasIndex(reply => new { reply.RequestId, reply.CreatedAtUtc });
        builder.HasIndex(reply => new { reply.State, reply.NextAttemptAtUtc });
        builder.HasOne<HelpdeskRequest>().WithMany().HasForeignKey(reply => reply.RequestId).OnDelete(DeleteBehavior.Cascade);
    }
}
