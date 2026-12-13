using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Persistence.Configurations;

internal sealed class ExternalDatabaseConnectionConfiguration : IEntityTypeConfiguration<ExternalDatabaseConnection>
{
    public void Configure(EntityTypeBuilder<ExternalDatabaseConnection> builder)
    {
        builder.ToTable("ExternalDatabaseConnections");
        builder.HasKey(connection => connection.Id);
        builder.HasIndex(connection => connection.Code).IsUnique().HasDatabaseName(IExternalDatabaseRepository.CodeConstraint);
        builder.Property(connection => connection.Code).HasMaxLength(80);
        builder.Property(connection => connection.Name).HasMaxLength(120);
        builder.Property(connection => connection.LastTestStatus).HasConversion<string>().HasMaxLength(16);
        builder.Property(connection => connection.LastTestErrorCode).HasMaxLength(120);
        builder.Property(connection => connection.Revision).IsConcurrencyToken();

        builder.OwnsOne(connection => connection.Target, target =>
        {
            target.Property(value => value.Host).HasColumnName("Host").HasMaxLength(253);
            target.Property(value => value.Port).HasColumnName("Port");
            target.Property(value => value.DatabaseName).HasColumnName("DatabaseName").HasMaxLength(128);
            target.Property(value => value.SqlUserName).HasColumnName("SqlUserName").HasMaxLength(128);
            target.Property(value => value.TlsMode).HasColumnName("TlsMode").HasConversion<string>().HasMaxLength(32);
            target.Property(value => value.HostNameInCertificate).HasColumnName("HostNameInCertificate").HasMaxLength(253);
            target.Property(value => value.CommandTimeoutSeconds).HasColumnName("CommandTimeoutSeconds");
        });
        builder.Navigation(connection => connection.Target).IsRequired();

        // Optional: only a pinned connection has one (AB-353).
        builder.OwnsOne(connection => connection.ServerCertificate, certificate =>
        {
            certificate.Property(value => value.Pem).HasColumnName("ServerCertificatePem").HasMaxLength(32768);
            certificate.Property(value => value.Thumbprint).HasColumnName("ServerCertificateThumbprint").HasMaxLength(40);
            certificate.Property(value => value.Subject).HasColumnName("ServerCertificateSubject").HasMaxLength(256);
            certificate.Property(value => value.NotAfterUtc).HasColumnName("ServerCertificateNotAfterUtc");
        });

        builder.OwnsOne(connection => connection.Password, password =>
        {
            password.Property(value => value.KeyId).HasColumnName("PasswordKeyId").HasMaxLength(32);
            password.Property(value => value.Ciphertext).HasColumnName("EncryptedPassword");
            password.Property(value => value.Nonce).HasColumnName("PasswordNonce");
            password.Property(value => value.Tag).HasColumnName("PasswordTag");
        });
        builder.Navigation(connection => connection.Password).IsRequired();
    }
}
