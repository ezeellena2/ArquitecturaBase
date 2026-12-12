using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Persistence.Configurations;
// ADR 0046: one row per voluntary check, by its operator and request; states and steps by name, like the provider.
internal sealed class AiConnectionCheckConfiguration : IEntityTypeConfiguration<AiConnectionCheck>
{
    public void Configure(EntityTypeBuilder<AiConnectionCheck> builder)
    {
        builder.ToTable("AiConnectionChecks");
        builder.HasKey(x => x.Id);
        builder.HasIndex(x => new { x.OperatorId, x.RequestId }).IsUnique();
        builder.HasIndex(x => x.StartedAtUtc);
        builder.Property(x => x.Provider).HasConversion(new AiProviderConverter()).HasMaxLength(20);
        builder.Property(x => x.Model).HasMaxLength(AiModelIdentifier.MaximumLength);
        builder.Property(x => x.Endpoint).HasMaxLength(AiProviderEndpoint.MaximumLength);
        builder.Property(x => x.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(x => x.ConnectionStep).HasConversion<string>().HasMaxLength(8);
        builder.Property(x => x.ToolCallStep).HasConversion<string>().HasMaxLength(8);
        builder.Property(x => x.ToolResultStep).HasConversion<string>().HasMaxLength(8);
        builder.Property(x => x.FailureCode).HasMaxLength(100);
    }
}
