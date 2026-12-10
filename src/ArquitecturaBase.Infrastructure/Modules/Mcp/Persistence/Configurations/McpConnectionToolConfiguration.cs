using ArquitecturaBase.Domain.Modules.Mcp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.Mcp.Persistence.Configurations;

internal sealed class McpConnectionToolConfiguration : IEntityTypeConfiguration<McpConnectionTool>
{
    public void Configure(EntityTypeBuilder<McpConnectionTool> builder)
    {
        builder.ToTable("McpConnectionTools");
        builder.HasKey(tool => tool.Id);
        builder.HasOne<McpConnection>().WithMany().HasForeignKey(tool => tool.ConnectionId).OnDelete(DeleteBehavior.Cascade);
        builder.HasIndex(tool => new { tool.ConnectionId, tool.Name }).IsUnique();
        builder.HasIndex(tool => tool.State);
        builder.Property(tool => tool.Name).HasMaxLength(128);
        builder.Property(tool => tool.Title).HasMaxLength(120);
        builder.Property(tool => tool.ServerDescription).HasMaxLength(2000);
        builder.Property(tool => tool.Compatibility).HasConversion<string>().HasMaxLength(24);
        builder.Property(tool => tool.State).HasConversion<string>().HasMaxLength(24);
        builder.Property(tool => tool.SchemaSha256).HasMaxLength(64);
        builder.Property(tool => tool.ApprovedSchemaSha256).HasMaxLength(64);
        builder.Property(tool => tool.RequiredPermissionCode).HasMaxLength(128);
        builder.Property(tool => tool.AdminDescription).HasMaxLength(300);
        builder.Property(tool => tool.Revision).IsConcurrencyToken();
    }
}
