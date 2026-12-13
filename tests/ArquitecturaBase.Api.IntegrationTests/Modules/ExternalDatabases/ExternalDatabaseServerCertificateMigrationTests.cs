using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

// AB-353: PinExternalDatabaseServerCertificate adds the pinned certificate. A connection that trusted any certificate behind
// the tunnel has none to pin, so it goes back to validating the certificate, untested, until someone uploads the one of
// its SQL Server. The others keep their test. Going back down leaves no pinned connection for the previous version.
[Collection(ApiTestGroup.Name)]
public sealed class ExternalDatabaseServerCertificateMigrationTests(ApiFactory factory)
{
    private const string Migration = "PinExternalDatabaseServerCertificate";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_connection_that_trusted_any_certificate_goes_back_to_validating_it_untested()
    {
        var connection = factory.NewDatabaseConnectionString("external_db_pin");
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("ConnectionStrings:appdb", connection));
        await using var scope = host.Services.CreateAsyncScope();
        await using var db = new ApplicationDbContext(scope.ServiceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>());
        var migrator = db.GetService<IMigrator>();
        var before = Before(db);
        try
        {
            await migrator.MigrateAsync(before, Ct);
            await InsertAsync(db, "tunnel", "TrustTunnelServerCertificate");
            await InsertAsync(db, "validated", "Mandatory");
            Assert.Equal(0, await ColumnsAsync(db));

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.Equal(4, await ColumnsAsync(db));
            Assert.Equal(["tunnel|Mandatory|Untested|true|2", "validated|Mandatory|Succeeded|false|1"], await RowsAsync(db));

            await db.Database.ExecuteSqlAsync($"""
                UPDATE "ExternalDatabaseConnections" SET "TlsMode" = 'PinnedServerCertificate', "LastTestStatus" = 'Succeeded',
                    "LastTestedAtUtc" = {factory.Clock.GetUtcNow().UtcDateTime}, "ServerCertificatePem" = 'pem',
                    "ServerCertificateThumbprint" = 'thumbprint', "ServerCertificateSubject" = 'sql',
                    "ServerCertificateNotAfterUtc" = {factory.Clock.GetUtcNow().UtcDateTime}
                WHERE "Code" = 'tunnel'
                """, Ct);
            await migrator.MigrateAsync(before, Ct);
            Assert.Equal(0, await ColumnsAsync(db));
            Assert.Equal(["tunnel|Mandatory|Untested|true|3", "validated|Mandatory|Succeeded|false|1"], await RowsAsync(db));

            await migrator.MigrateAsync(cancellationToken: Ct);
            Assert.Equal(4, await ColumnsAsync(db));
        }
        finally { await db.Database.EnsureDeletedAsync(CancellationToken.None); }
    }

    // The migration right before this one, whichever it is.
    private static string Before(ApplicationDbContext db) =>
        db.Database.GetMigrations().TakeWhile(migration => !migration.EndsWith("_" + Migration, StringComparison.Ordinal)).Last();

    private async Task InsertAsync(ApplicationDbContext db, string code, string tlsMode)
    {
        var testedAtUtc = factory.Clock.GetUtcNow().UtcDateTime;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "ExternalDatabaseConnections" ("Id", "Code", "Name", "Host", "Port", "DatabaseName", "SqlUserName", "TlsMode",
                "CommandTimeoutSeconds", "PasswordKeyId", "EncryptedPassword", "PasswordNonce", "PasswordTag", "IsEnabled",
                "LastTestedAtUtc", "LastTestStatus", "LastTestLatencyMs", "Revision", "CreatedAtUtc")
            VALUES ({Guid.CreateVersion7()}, {code}, {code}, '127.0.0.1', 14330, 'erp', 'reader', {tlsMode}, 10, 'test',
                {new byte[] { 1 }}, {new byte[12]}, {new byte[16]}, true, {testedAtUtc}, 'Succeeded', 12, 1, {testedAtUtc})
            """, Ct);
    }

    private static Task<string[]> RowsAsync(ApplicationDbContext db) => db.Database.SqlQueryRaw<string>("""
        SELECT concat("Code", '|', "TlsMode", '|', "LastTestStatus", '|', ("LastTestedAtUtc" IS NULL)::text, '|', "Revision") AS "Value"
        FROM "ExternalDatabaseConnections" ORDER BY "Code"
        """).ToArrayAsync(Ct);

    private static Task<int> ColumnsAsync(ApplicationDbContext db) => db.Database.SqlQueryRaw<int>("""
        SELECT COUNT(*)::int AS "Value" FROM information_schema.columns WHERE table_name = 'ExternalDatabaseConnections'
            AND column_name IN ('ServerCertificatePem', 'ServerCertificateThumbprint', 'ServerCertificateSubject', 'ServerCertificateNotAfterUtc')
        """).SingleAsync(Ct);
}
