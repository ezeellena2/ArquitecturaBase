using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Domain.UnitTests.Modules.ExternalDatabases;

public class ExternalDatabaseConnectionTests
{
    [Theory]
    [InlineData("erp-central", true)]
    [InlineData("ERP Central", false)]
    [InlineData("erp--central", false)]
    [InlineData("-erp", false)]
    [InlineData("erp-", false)]
    public void Code_must_be_a_stable_slug(string code, bool valid) =>
        Assert.Equal(valid, ExternalDatabaseConnection.IsValidCode(code));

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("127.0.0.2", false)]
    [InlineData("localhost", false)]
    public void Tunnel_certificate_trust_requires_the_exact_loopback_host(string host, bool valid) =>
        Assert.Equal(valid, ExternalDatabaseConnection.CanUseTls(host, ExternalDatabaseTlsMode.TrustTunnelServerCertificate, null));

    [Theory]
    [InlineData("0169.0254.0169.0254")]
    [InlineData("127.1")]
    [InlineData("0x7f000001")]
    [InlineData("sql.example.com,1433")]
    [InlineData("sql.example.com.")]
    [InlineData("tcp:sql.example.com")]
    public void Host_rejects_noncanonical_addresses_and_sql_data_sources(string host) =>
        Assert.False(ExternalDatabaseConnection.IsValidHost(host));

    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("sql-server.example.com")]
    [InlineData("sql-server")]
    [InlineData("::1")]
    public void Host_accepts_canonical_addresses_and_dns_names(string host) =>
        Assert.True(ExternalDatabaseConnection.IsValidHost(host));

    [Fact]
    public void Credential_replacement_invalidates_the_test_and_increments_the_revision()
    {
        var target = new ExternalDatabaseTarget("127.0.0.1", 14330, "erp", "reader",
            ExternalDatabaseTlsMode.TrustTunnelServerCertificate, null, 10);
        var connection = new ExternalDatabaseConnection(Guid.CreateVersion7(), "erp", "ERP", target, Secret("First"), true);
        connection.RecordTest(new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc), 12, null);
        connection.Update("erp", "ERP renombrado", target, null, false);
        Assert.Equal(ExternalDatabaseTestStatus.Succeeded, connection.LastTestStatus);

        connection.Update("erp", "ERP renombrado", target, Secret("Second"), true);

        Assert.Equal(4, connection.Revision);
        Assert.Equal(ExternalDatabaseTestStatus.Untested, connection.LastTestStatus);
        Assert.Null(connection.LastTestedAtUtc);
        Assert.Null(connection.LastTestLatencyMs);
        Assert.Null(connection.LastTestErrorCode);
    }

    private static ExternalDatabasePassword Secret(string keyId) => new(keyId, [1], [2], [3]);

    [Fact]
    public void Saving_identical_settings_keeps_the_revision()
    {
        var target = new ExternalDatabaseTarget("127.0.0.1", 14330, "erp", "reader",
            ExternalDatabaseTlsMode.TrustTunnelServerCertificate, null, 10);
        var connection = new ExternalDatabaseConnection(Guid.CreateVersion7(), "erp", "ERP", target, Secret("First"), true);

        connection.Update("erp", "ERP", target with { }, null, true);

        Assert.Equal(1, connection.Revision);
    }
}
