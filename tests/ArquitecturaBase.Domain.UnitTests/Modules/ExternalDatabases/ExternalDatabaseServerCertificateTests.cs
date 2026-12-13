using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Domain.UnitTests.Modules.ExternalDatabases;

/// <summary>The certificate an administrator exports from the SQL Server behind the tunnel and uploads (AB-353).</summary>
public class ExternalDatabaseServerCertificateTests
{
    private static readonly DateTimeOffset notBefore = new(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset notAfter = new(2036, 3, 12, 15, 30, 0, TimeSpan.Zero);

    [Fact]
    public void A_der_file_gives_the_subject_the_windows_thumbprint_and_the_expiry()
    {
        using var certificate = SelfSigned("CN=sql-norte, O=Sucursal Norte");

        var read = ExternalDatabaseServerCertificate.Read(certificate.Export(X509ContentType.Cert));

        Assert.True(read.IsSuccess, read.Error.Code);
        Assert.Equal("sql-norte", read.Value.Subject);
        Assert.Equal(certificate.Thumbprint, read.Value.Thumbprint);
        Assert.Matches("^[0-9A-F]{40}$", read.Value.Thumbprint);
        Assert.Equal(notAfter.UtcDateTime, read.Value.NotAfterUtc);
        Assert.Equal(DateTimeKind.Utc, read.Value.NotAfterUtc.Kind);
        Assert.Equal(certificate.ExportCertificatePem(), read.Value.Pem);
    }

    [Fact]
    public void A_pem_file_gives_the_same_certificate_as_its_der_file()
    {
        using var certificate = SelfSigned("CN=sql-norte");

        var der = ExternalDatabaseServerCertificate.Read(certificate.Export(X509ContentType.Cert));
        var pem = ExternalDatabaseServerCertificate.Read(Encoding.ASCII.GetBytes(certificate.ExportCertificatePem() + "\n"));

        Assert.True(pem.IsSuccess, pem.Error.Code);
        Assert.Equal(der.Value, pem.Value);
    }

    [Fact]
    public void A_file_with_the_private_key_is_rejected()
    {
        using var certificate = SelfSigned("CN=sql-norte");
        using var key = certificate.GetRSAPrivateKey()!;
        var pemWithKey = certificate.ExportCertificatePem() + "\n" + key.ExportPkcs8PrivateKeyPem();

        Assert.Equal(ExternalDatabaseErrors.ServerCertificateUnreadable,
            ExternalDatabaseServerCertificate.Read(Encoding.ASCII.GetBytes(pemWithKey)).Error);
        Assert.Equal(ExternalDatabaseErrors.ServerCertificateUnreadable,
            ExternalDatabaseServerCertificate.Read(certificate.Export(X509ContentType.Pkcs12)).Error);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not a certificate")]
    [InlineData("-----BEGIN CERTIFICATE-----\nAAAA\n-----END CERTIFICATE-----")]
    public void A_file_that_is_not_a_certificate_is_rejected(string content) =>
        Assert.Equal(ExternalDatabaseErrors.ServerCertificateUnreadable,
            ExternalDatabaseServerCertificate.Read(Encoding.ASCII.GetBytes(content)).Error);

    [Fact]
    public void A_file_over_the_limit_is_rejected_without_reading_it()
    {
        using var certificate = SelfSigned("CN=sql-norte");
        var padded = certificate.ExportCertificatePem() + new string('\n', ExternalDatabaseServerCertificate.MaxFileBytes);

        Assert.Equal(ExternalDatabaseErrors.ServerCertificateUnreadable,
            ExternalDatabaseServerCertificate.Read(Encoding.ASCII.GetBytes(padded)).Error);
    }

    internal static X509Certificate2 SelfSigned(string subject)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(notBefore, notAfter);
    }

    internal static ExternalDatabaseServerCertificate Pinned(string subject = "CN=sql-norte")
    {
        using var certificate = SelfSigned(subject);
        return ExternalDatabaseServerCertificate.Read(certificate.Export(X509ContentType.Cert)).Value;
    }
}
