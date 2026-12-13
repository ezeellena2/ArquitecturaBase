using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

/// <summary>Fixed certificates for a SQL Server behind the tunnel, as its administrator would make one (AB-353).</summary>
internal static class TestServerCertificates
{
    /// <summary>A self-signed server certificate with its exportable RSA key, valid for ten years from 2026-12-01.</summary>
    public static (X509Certificate2 Certificate, RSA Key) Create(string subject = "CN=localhost")
    {
        var key = RSA.Create(2048);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        var notBefore = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
        return (request.CreateSelfSigned(notBefore, notBefore.AddYears(10)), key);
    }

    /// <summary>The file an administrator uploads: the certificate alone, in DER.</summary>
    public static byte[] File(X509Certificate2 certificate) => certificate.Export(X509ContentType.Cert);

    public static ExternalDatabaseServerCertificate Pin(X509Certificate2 certificate) =>
        ExternalDatabaseServerCertificate.Read(File(certificate)).Value;

    /// <summary>A certificate no server of the test presents.</summary>
    public static ExternalDatabaseServerCertificate Other()
    {
        var (certificate, key) = Create("CN=another-sql-server");
        using (certificate)
        using (key)
        {
            return Pin(certificate);
        }
    }
}
