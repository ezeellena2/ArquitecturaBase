using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Persistence.Configurations;

internal sealed class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> builder)
    {
        builder.Property(user => user.DisplayName).HasMaxLength(ApplicationUser.DisplayNameMaxLength);
        builder.Property(user => user.Culture).HasMaxLength(ApplicationUser.CultureMaxLength);
        builder.Property(user => user.TimeZoneId).HasMaxLength(ApplicationUser.TimeZoneIdMaxLength);

        // El correo es opcional, y que no se repita lo garantiza la base: su índice EmailIndex pasa a único, y en
        // Postgres un índice único admite varios NULL.
        builder.HasIndex(user => user.NormalizedEmail).IsUnique();

        // El número de WhatsApp, en formato internacional. Único como el correo: una cuenta borrada conserva el suyo,
        // y mientras un número cargado por un administrador espera que lo verifiquen, nadie más lo puede usar.
        builder.Property(user => user.PhoneNumber).HasMaxLength(PhoneNumber.MaxLength);
        builder.HasIndex(user => user.PhoneNumber).IsUnique();

        // EC-2: el listado paginado de administración (/api/users) filtra siempre cuentas no borradas lógicamente y ordena
        // por defecto por CreatedAtUtc DESC, Id ASC, con filtro frecuente por estado (IsActive).
        builder.HasIndex(user => new { user.CreatedAtUtc, user.Id })
            .HasDatabaseName("IX_AspNetUsers_NotDeleted_CreatedAtUtc_Id")
            .IsDescending(true, false)
            .HasFilter("NOT \"IsDeleted\"");

        builder.HasIndex(user => new { user.IsActive, user.CreatedAtUtc, user.Id })
            .HasDatabaseName("IX_AspNetUsers_NotDeleted_IsActive_CreatedAtUtc_Id")
            .IsDescending(false, true, false)
            .HasFilter("NOT \"IsDeleted\"");
    }
}
