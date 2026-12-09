using System.Text.Json;
using ArquitecturaBase.Domain.Files;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Configurations;

/// <summary>
/// El pedido es su propia cola: «Mis pedidos» lee por quien pidió y la fecha, y el worker por estado y próxima vuelta. La
/// clave del ticket es única cuando existe, la última defensa contra guardar dos pedidos con el mismo ticket.
/// </summary>
internal sealed class HelpdeskRequestConfiguration : IEntityTypeConfiguration<HelpdeskRequest>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public void Configure(EntityTypeBuilder<HelpdeskRequest> builder)
    {
        // El contexto no tiene un DbSet del módulo: la tabla fija su nombre.
        builder.ToTable("HelpdeskRequests");
        builder.HasKey(request => request.Id);
        builder.Property(request => request.Type).HasConversion<string>().HasMaxLength(20);
        builder.Property(request => request.Origin).HasConversion<string>().HasMaxLength(20).HasDefaultValue(HelpdeskRequestOrigin.App);
        builder.Property(request => request.State).HasConversion<string>().HasMaxLength(20);
        builder.Property(request => request.Title).HasMaxLength(HelpdeskRequest.MaxTitleLength);
        builder.Property(request => request.Description).HasMaxLength(HelpdeskRequest.MaxDescriptionLength);
        builder.Property(request => request.SearchText).HasMaxLength(HelpdeskRequest.MaxSearchTextLength).HasDefaultValue("");
        builder.Property(request => request.RequesterName).HasMaxLength(HelpdeskRequest.MaxRequesterNameLength);
        builder.Property(request => request.RequesterEmail).HasMaxLength(HelpdeskRequest.MaxRequesterEmailLength);
        builder.Property(request => request.ScreenName).HasMaxLength(HelpdeskRequest.MaxScreenNameLength);
        builder.Property(request => request.ScreenPath).HasMaxLength(HelpdeskRequest.MaxScreenPathLength);
        builder.Property(request => request.LastTraceId).HasMaxLength(HelpdeskRequest.MaxTraceIdLength);
        builder.Property(request => request.AppVersion).HasMaxLength(HelpdeskRequest.MaxAppVersionLength);
        builder.Property(request => request.TicketKey).HasMaxLength(HelpdeskRequest.MaxTicketKeyLength);
        builder.Property(request => request.TicketStatus).HasConversion<string>().HasMaxLength(20);

        // La clasificación con IA (fase 5): sin decidir en los pedidos de antes, y las opciones de Jira que se le dieron, en JSONB.
        builder.Property(request => request.ClassificationState).HasConversion<string>().HasMaxLength(20)
            .HasDefaultValue(HelpdeskClassificationState.Undecided);
        builder.Property(request => request.ClassificationOptions).HasColumnType("jsonb").HasConversion(
            value => Serialize(value),
            value => Deserialize(value),
            new ValueComparer<HelpdeskClassificationOptions?>(
                (left, right) => Serialize(left) == Serialize(right),
                value => Serialize(value).GetHashCode(StringComparison.Ordinal),
                value => Deserialize(Serialize(value))));
        builder.Property(request => request.ClassificationComponentId).HasMaxLength(HelpdeskRequest.MaxClassificationOptionIdLength);
        builder.Property(request => request.ClassificationComponentName).HasMaxLength(HelpdeskRequest.MaxClassificationOptionNameLength);
        builder.Property(request => request.ClassificationPriorityId).HasMaxLength(HelpdeskRequest.MaxClassificationOptionIdLength);
        builder.Property(request => request.ClassificationPriorityName).HasMaxLength(HelpdeskRequest.MaxClassificationOptionNameLength);
        builder.Property(request => request.ClassificationReason).HasMaxLength(HelpdeskRequest.MaxClassificationReasonLength);
        builder.Property(request => request.UnclassifiedReason).HasConversion<string>().HasMaxLength(20);

        // El pedido «Sistema» (fase 6): uno por falla distinta, así la misma falla se cuenta o reabre el que ya existe. Las
        // ocurrencias tienen 0 por omisión en la base, así la versión anterior sigue creando pedidos sin conocer la columna.
        builder.Property(request => request.FailureFingerprint).HasMaxLength(HelpdeskRequest.MaxFailureFingerprintLength);
        builder.Property(request => request.FailureOccurrences).HasDefaultValue(0);
        builder.HasIndex(request => request.FailureFingerprint).IsUnique().HasFilter("\"FailureFingerprint\" IS NOT NULL");

        builder.HasIndex(request => new { request.CreatedAtUtc, request.Id }).IsDescending();
        builder.HasIndex(request => new { request.Origin, request.CreatedAtUtc });
        builder.HasIndex(request => new { request.RequesterUserId, request.CreatedAtUtc });
        builder.HasIndex(request => new { request.State, request.NextAttemptAtUtc });
        builder.HasIndex(request => new { request.TicketStatus, request.ClosedAtUtc });
        builder.HasIndex(request => request.TicketKey).IsUnique().HasFilter("\"TicketKey\" IS NOT NULL");
        builder.HasIndex(request => request.ProposalId).IsUnique().HasFilter("\"ProposalId\" IS NOT NULL");
        builder.HasIndex(request => request.SearchText).HasMethod("GIN").IsTsVectorExpressionIndex("simple");
        builder.HasIndex(request => request.VideoFileId);
        builder.HasOne<StoredFile>().WithMany().HasForeignKey(request => request.VideoFileId).OnDelete(DeleteBehavior.Restrict);

        builder.HasMany(request => request.Attachments).WithOne().HasForeignKey(attachment => attachment.RequestId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(request => request.Attachments).UsePropertyAccessMode(PropertyAccessMode.Field);

        // Un comentario que ya no está en Jira sale de la colección y EF lo borra.
        builder.HasMany(request => request.SupportComments).WithOne().HasForeignKey(comment => comment.RequestId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(request => request.SupportComments).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.HasMany(request => request.Followers).WithOne().HasForeignKey(follower => follower.RequestId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(request => request.Followers).UsePropertyAccessMode(PropertyAccessMode.Field);
    }

    private static string Serialize(HelpdeskClassificationOptions? options) => JsonSerializer.Serialize(options, JsonOptions);

    private static HelpdeskClassificationOptions? Deserialize(string json) =>
        JsonSerializer.Deserialize<HelpdeskClassificationOptions>(json, JsonOptions);
}
