using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

/// <summary>
/// SqlClient takes the pinned certificate only as a file path. Each test writes its own copy, public data without the key,
/// and removes it when the connection is closed.
/// </summary>
internal sealed class PinnedServerCertificateFile : IDisposable
{
    private PinnedServerCertificateFile(string path) => Path = path;

    public string Path { get; }

    public static PinnedServerCertificateFile Write(ExternalDatabaseServerCertificate certificate)
    {
        var path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "external-database-" + Guid.NewGuid().ToString("N") + ".pem");
        File.WriteAllText(path, certificate.Pem);
        return new PinnedServerCertificateFile(path);
    }

    public void Dispose()
    {
        try
        {
            File.Delete(Path);
        }
        catch (IOException)
        {
            // A copy left behind holds a public certificate: the temporary folder is cleaned with the replica.
        }
    }
}
