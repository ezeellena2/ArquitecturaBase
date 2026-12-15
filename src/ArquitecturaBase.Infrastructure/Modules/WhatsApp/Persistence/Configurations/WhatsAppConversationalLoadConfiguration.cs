using ArquitecturaBase.Domain.Modules.WhatsApp;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Configurations;

// AB-338: the load in course of a conversation. The form's ids are opaque, without a foreign key; the values and files are content of
// the chat, encrypted (H16), and go when the load ends.
internal sealed class WhatsAppConversationalLoadConfiguration : IEntityTypeConfiguration<WhatsAppConversationalLoad>
{
    public void Configure(EntityTypeBuilder<WhatsAppConversationalLoad> builder)
    {
        builder.ToTable("WhatsAppConversationalLoads");
        builder.HasKey(load => load.Id);
        // What the JSON columns hold, read back by the entity.
        builder.Ignore(load => load.Values);
        builder.Ignore(load => load.Files);
        builder.Ignore(load => load.IsActive);
        builder.Ignore(load => load.IsFinished);
        builder.Ignore(load => load.ReceiptUncertain);
        builder.Ignore(load => load.ConfirmingFiles);
        builder.Ignore(load => load.Pending);
        builder.Ignore(load => load.ReviewFieldIds);
        builder.Ignore(load => load.DefaultFieldIds);
        builder.Property(load => load.State).HasConversion<string>().HasMaxLength(16);
        builder.Property(load => load.Culture).HasMaxLength(2);
        builder.Property(load => load.ValuesJson).HasConversion(WhatsAppChatContent.Text).HasColumnType("bytea");
        builder.Property(load => load.FilesJson).HasConversion(WhatsAppChatContent.Text).HasColumnType("bytea");
        // Rule 4: the files as the capture of the receipt sends them, sealed when it is taken and emptied when it ends.
        builder.Property(load => load.ConfirmingFilesJson).HasConversion(WhatsAppChatContent.Text).HasColumnType("bytea");
        // E5: what the revision asked about a file, with what a file was read to say: content of the chat, encrypted like the values.
        builder.Property(load => load.PendingJson).HasConversion(WhatsAppChatContent.Text).HasColumnType("bytea");
        // The ids of the questions its summary asked to check: no value of a response.
        builder.Property(load => load.ReviewJson).HasMaxLength(16 * 1024);
        builder.Property(load => load.ConfirmingTapWaMessageId).HasMaxLength(WhatsAppMessage.MaxWaMessageIdLength);
        builder.Property(load => load.ReasonCode).HasMaxLength(WhatsAppConversationalLoad.MaxReasonCodeLength);
        builder.HasOne<WhatsAppContact>().WithMany().HasForeignKey(load => load.ContactId).OnDelete(DeleteBehavior.Restrict);
        // Rule 2: one load in course per conversation; the ended ones stay for the origin of their response.
        builder.HasIndex(load => load.ContactId).IsUnique()
            .HasFilter("\"State\" IN ('InProgress', 'Paused', 'Confirming')").HasDatabaseName("IX_WhatsAppConversationalLoads_Active");
        // The filtered index does not cover every load: the foreign key keeps its own.
        builder.HasIndex(load => load.ContactId, "IX_WhatsAppConversationalLoads_ContactId");
        builder.HasIndex(load => load.ReceiptId).IsUnique();
        // CC-D8: the loads whose time runs out, in the order the retention takes them.
        builder.HasIndex(load => new { load.ExpiresAtUtc, load.Id }).HasFilter("\"State\" IN ('InProgress', 'Paused')");
    }
}
