using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.ExternalDatabases;

/// <summary>
/// The certificate the SQL Server behind the tunnel presents, as its administrator exports it, without the private key
/// (AB-353). A pinned connection logs in only to a server that presents exactly this certificate.
/// </summary>
public sealed record ExternalDatabaseServerCertificate
{
    /// <summary>A certificate file is a few KB. A larger upload is not one.</summary>
    public const int MaxFileBytes = 16 * 1024;

    private const int MaxSubjectLength = 256;

    private ExternalDatabaseServerCertificate(string pem, string thumbprint, string subject, DateTime notAfterUtc)
    {
        Pem = pem;
        Thumbprint = thumbprint;
        Subject = subject;
        NotAfterUtc = notAfterUtc;
    }

    /// <summary>The certificate alone, in PEM.</summary>
    public string Pem { get; }

    /// <summary>The SHA-1 thumbprint in uppercase, as Windows and SQL Server Configuration Manager show it.</summary>
    public string Thumbprint { get; }

    /// <summary>Who the certificate was issued to (its common name).</summary>
    public string Subject { get; }

    public DateTime NotAfterUtc { get; }

    /// <summary>Reads a .cer, .crt or .pem file, binary or text. A file with a private key is refused.</summary>
    public static Result<ExternalDatabaseServerCertificate> Read(ReadOnlySpan<byte> file)
    {
        if (file.IsEmpty || file.Length > MaxFileBytes)
        {
            return ExternalDatabaseErrors.ServerCertificateUnreadable;
        }

        try
        {
            using var certificate = IsText(file) ? ReadPem(Encoding.ASCII.GetString(file)) : X509CertificateLoader.LoadCertificate(file);
            if (certificate is null || certificate.HasPrivateKey)
            {
                return ExternalDatabaseErrors.ServerCertificateUnreadable;
            }

            var subject = certificate.GetNameInfo(X509NameType.SimpleName, forIssuer: false);
            return new ExternalDatabaseServerCertificate(certificate.ExportCertificatePem(), certificate.Thumbprint,
                subject.Length > MaxSubjectLength ? subject[..MaxSubjectLength] : subject, certificate.NotAfter.ToUniversalTime());
        }
        catch (CryptographicException)
        {
            return ExternalDatabaseErrors.ServerCertificateUnreadable;
        }
    }

    // A PEM file is plain ASCII. A DER or PKCS #12 file starts with a SEQUENCE tag, which is not printable.
    private static bool IsText(ReadOnlySpan<byte> file) => file[0] != 0x30;

    private static X509Certificate2? ReadPem(string text)
    {
        // The private key must never travel: a file that carries one is refused, not trimmed.
        if (text.Contains("PRIVATE KEY", StringComparison.Ordinal) || !text.Contains("-----BEGIN CERTIFICATE-----", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            return X509Certificate2.CreateFromPem(text);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
