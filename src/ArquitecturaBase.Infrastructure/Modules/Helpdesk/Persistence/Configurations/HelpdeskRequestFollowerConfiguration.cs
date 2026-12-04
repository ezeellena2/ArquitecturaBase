using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Configurations;

/// <summary>Quienes siguen un pedido con «A mí también me pasa», uno por persona en cada pedido.</summary>
internal sealed class HelpdeskRequestFollowerConfiguration : IEntityTypeConfiguration<HelpdeskRequestFollower>
{
    public void Configure(EntityTypeBuilder<HelpdeskRequestFollower> builder)
    {
        builder.ToTable("HelpdeskRequestFollowers");
        builder.HasKey(follower => follower.Id);
        // El id lo pone el dominio: un seguidor nuevo que aparece en la colección de un pedido seguido se inserta.
        builder.Property(follower => follower.Id).ValueGeneratedNever();
        builder.HasIndex(follower => new { follower.RequestId, follower.UserId }).IsUnique();
        builder.HasIndex(follower => new { follower.UserId, follower.RequestId });
    }
}
