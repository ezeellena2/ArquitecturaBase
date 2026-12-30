using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ArquitecturaBase.Application.Modules.ExternalDatabases;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace AssistantQualification;

// channel-agent only: the real business query of the app over a fictitious source. Its connection is saved and tested with its own service in
// the isolated database; what would open a SQL Server is a double in memory, so nothing leaves this process.
internal static partial class QualificationHost
{
    static partial void AddAgentDataModule(HostApplicationBuilder builder)
    {
        // A key ring of this run alone, never the installation's. The source stays inside the default range of local tunnels.
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ExternalDatabases:SecretProtection:InstallationId"] = "assistant-qualification",
            ["ExternalDatabases:SecretProtection:ActiveKeyId"] = "qualification",
            ["ExternalDatabases:SecretProtection:Keys:qualification"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            ["ExternalDatabases:AllowedLocalTunnelPortRange"] = "14330-14399",
        });
        builder.Services.AddExternalDatabasesApplication().AddExternalDatabasesInfrastructure();
        builder.Services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester, QualificationDataSource>());
        builder.Services.Replace(ServiceDescriptor.Singleton<IExternalQuerySession, QualificationDataSource>());
    }
}

internal static partial class QualificationAgentData
{
    static partial void ResolveInstalled(List<string> permissions, ref Func<IServiceProvider, CancellationToken, Task>? seed)
    {
        permissions.Add(ExternalDatabasesPermissions.Query);
        seed = SeedAsync;
    }

    private static async Task SeedAsync(IServiceProvider services, CancellationToken ct)
    {
        var databases = services.GetRequiredService<IExternalDatabaseService>();
        var saved = await databases.SaveAsync(new SaveExternalDatabaseRequest(null, null, "ventas", "Fictitious sales", "127.0.0.1", 14330, "fictitious", "reader",
            "fictitious", ExternalDatabaseTlsMode.PinnedServerCertificate, null, 10, true, Certificate(services.GetRequiredService<TimeProvider>())), ct);
        if (saved.IsFailure || (await databases.TestAsync(saved.Value.Id, ct)).IsFailure)
            throw new InvalidOperationException("Qualification data source seed failed.");
    }

    // A server certificate to pin, as an administrator uploads it (DER in base64). Its key is discarded: no server presents it.
    private static string Certificate(TimeProvider clock)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], critical: false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        request.CertificateExtensions.Add(names.Build());
        var today = clock.GetUtcNow().Date;
        using var certificate = request.CreateSelfSigned(today.AddDays(-1), today.AddYears(1));
        return Convert.ToBase64String(certificate.Export(X509ContentType.Cert));
    }
}

// The source in memory: one table of sales, whatever is searched, and one figure, whatever is asked of that table.
internal sealed class QualificationDataSource : IExternalDatabaseTester, IExternalQuerySession
{
    private const string Table = "dbo.Ventas";

    public Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken) => Task.FromResult(Result.Success());

    public Task<Result<IReadOnlyList<string>>> SearchAsync(ExternalDatabaseTestRow connection, ExternalQueryState state, IReadOnlyList<string> terms,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        state.Discovered.Add(Table);
        return Task.FromResult(Result.Success<IReadOnlyList<string>>([Table]));
    }

    public Task<Result<IReadOnlyList<string>>> DescribeAsync(ExternalDatabaseTestRow connection, ExternalQueryState state, IReadOnlyList<string> names,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!names.Any(state.Discovered.Contains)) return Task.FromResult(Result.Success<IReadOnlyList<string>>([]));
        state.Described.Add(Table);
        return Task.FromResult(Result.Success<IReadOnlyList<string>>([Table + " (Fecha date, Total int)"]));
    }

    public Task<Result<ExternalQueryResult>> QueryAsync(ExternalDatabaseTestRow connection, ExternalQueryState state, string sql, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(sql);
        // As the app's session: it only takes a table already described, and says how to go on.
        var known = state.Described.Contains(Table) && sql.Contains("Ventas", StringComparison.OrdinalIgnoreCase);
        state.RetryHint = known ? null : "Retry one read-only SELECT. Use exact described schema.table names, no hints or external sources.";
        return Task.FromResult<Result<ExternalQueryResult>>(known
            ? new ExternalQueryResult(["Total"], [[QualificationAgentData.Figure]], false)
            : ExternalDatabaseErrors.Unavailable);
    }
}
