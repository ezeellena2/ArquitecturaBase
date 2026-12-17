using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Persistence.Configurations;

internal sealed class AiAssistantTurnConfiguration : IEntityTypeConfiguration<AiAssistantTurn>
{
    public void Configure(EntityTypeBuilder<AiAssistantTurn> builder)
    {
        builder.ToTable("AiAssistantTurns", table => table.HasCheckConstraint("CK_AiAssistantTurns_Ordinal", "\"Ordinal\" > 0"));
        builder.HasKey(turn => turn.Id);
        builder.Property(turn => turn.ChannelId).HasMaxLength(AiConversation.MaximumChannelIdLength).IsRequired().HasDefaultValue("home");
        builder.Property(turn => turn.State).HasConversion<string>().HasMaxLength(20);
        builder.Property(turn => turn.Provider).HasConversion(new AiProviderConverter()).HasMaxLength(20);
        builder.Property(turn => turn.Stage).HasMaxLength(20);
        builder.Property(turn => turn.Culture).HasMaxLength(10);
        builder.Property(turn => turn.TimeZoneId).HasMaxLength(100);
        builder.Property(turn => turn.Model).HasMaxLength(150);
        builder.Property(turn => turn.ExecutionProfileJson).HasMaxLength(AiAssistantTurn.MaximumExecutionProfileBytes);
        builder.Property(turn => turn.AudioSeconds).HasColumnType("numeric");
        builder.Property(turn => turn.AttachmentKey).HasMaxLength(AiAssistantTurn.MaximumAttachmentKeyLength);
        builder.Property(turn => turn.AttachmentSha256).HasMaxLength(64);
        builder.Property(turn => turn.TraceParent).HasMaxLength(AiAssistantTurn.TraceParentLength);
        builder.Property(turn => turn.FailureCode).HasMaxLength(100);
        builder.Property(turn => turn.Revision).IsConcurrencyToken();
        builder.Property(turn => turn.Fence).IsConcurrencyToken();
        builder.HasIndex(turn => new { turn.ConversationId, turn.Ordinal }).IsUnique();
        builder.HasIndex(turn => turn.ConversationId).IsUnique().HasFilter("\"State\" IN ('Pending', 'Running')");
        builder.HasIndex(turn => new { turn.OwnerUserId, turn.ChannelId, turn.ChannelConversationId }).IsUnique().AreNullsDistinct(false)
            .HasFilter("\"ChannelId\" <> 'home' AND \"State\" IN ('Pending', 'Running') AND ((CASE WHEN \"ExecutionProfileJson\" IS JSON OBJECT THEN \"ExecutionProfileJson\"::jsonb -> 'purpose' END) IS NULL OR (CASE WHEN \"ExecutionProfileJson\" IS JSON OBJECT THEN \"ExecutionProfileJson\"::jsonb -> 'purpose' END) NOT IN ('1'::jsonb, '2'::jsonb))");
        builder.HasIndex(turn => new { turn.State, turn.SubmittedAtUtc, turn.Id });
        builder.HasIndex(turn => new { turn.State, turn.DeadlineAtUtc });
        // Whether a conversation still has a turn whose content has not expired, purged or not (the retention of I3).
        builder.HasIndex(turn => turn.ContentExpiresAtUtc);
        // I20: the turns that still have content, by expiry: the purge and the measurement read only these, never the purged history.
        builder.HasIndex(turn => new { turn.ContentExpiresAtUtc, turn.Id }, "IX_AiAssistantTurns_Content_ContentExpiresAtUtc_Id")
            .HasFilter("\"ProtectedQuestion\" IS NOT NULL");
        builder.HasIndex(turn => new { turn.OwnerUserId, turn.ContentExpiresAtUtc, turn.Id }, "IX_AiAssistantTurns_OwnerRetainedContent")
            .HasFilter("\"ProtectedQuestion\" IS NOT NULL");
        builder.HasIndex(turn => new { turn.SubmittedAtUtc, turn.Provider, turn.Model }, "IX_AiAssistantTurns_PeriodUsage")
            .HasFilter("\"ProviderSteps\" > 0")
            .IncludeProperties(turn => new
            {
                turn.ProviderSteps, turn.UsageUnknown, turn.InputTokens, turn.OutputTokens,
                turn.CachedInputTokens, turn.CacheWriteTokens, turn.AudioSeconds, turn.IsTechnical,
            });
        // The private audio of a dictated Home turn is kept while a turn that names it keeps its content.
        builder.HasIndex(turn => turn.AudioRequestId).HasFilter("\"AudioRequestId\" IS NOT NULL");
        // The private copy of a spreadsheet is kept while a turn that has it, own or inherited, keeps its content.
        builder.HasIndex(turn => turn.AttachmentKey).HasFilter("\"AttachmentKey\" IS NOT NULL");
        builder.HasOne(turn => turn.Conversation).WithMany()
            .HasForeignKey(turn => new { turn.ConversationId, turn.OwnerUserId })
            .HasPrincipalKey(conversation => new { conversation.Id, conversation.OwnerUserId })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasQueryFilter(turn => turn.Conversation.State == AiConversationState.Active);
    }
}
