using ArquitecturaBase.Domain.Modules.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.Mcp.Persistence.Configurations;

internal sealed class McpConnectionConfiguration : IEntityTypeConfiguration<McpConnection>
{
    public void Configure(EntityTypeBuilder<McpConnection> builder)
    {
        builder.ToTable("McpConnections");
        builder.HasKey(connection => connection.Id);
        builder.Property(connection => connection.Name).HasMaxLength(120);
        builder.Property(connection => connection.Url).HasMaxLength(2048);
        builder.Property(connection => connection.HeaderName).HasMaxLength(64);
        builder.Property(connection => connection.AuthMode).HasConversion<string>().HasMaxLength(16);
        builder.Property(connection => connection.LastDiscoveryStatus).HasConversion<string>().HasMaxLength(16);
        builder.Property(connection => connection.LastDiscoveryErrorCode).HasMaxLength(96);
        builder.Property(connection => connection.Revision).IsConcurrencyToken();
    }
}
