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
    public void The_pinned_certificate_requires_the_exact_loopback_host(string host, bool valid) =>
        Assert.Equal(valid, ExternalDatabaseConnection.CanUseTls(host, ExternalDatabaseTlsMode.PinnedServerCertificate, null));

    [Fact]
    public void The_pinned_certificate_replaces_the_certificate_name() =>
        Assert.False(ExternalDatabaseConnection.CanUseTls("127.0.0.1", ExternalDatabaseTlsMode.PinnedServerCertificate, "sql-norte"));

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
        var target = Pinned();
        var connection = new ExternalDatabaseConnection(Guid.CreateVersion7(), "erp", "ERP", target, certificate, Secret("First"), true);
        connection.RecordTest(new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc), 12, null);
        connection.Update("erp", "ERP renombrado", target, null, null, false);
        Assert.Equal(ExternalDatabaseTestStatus.Succeeded, connection.LastTestStatus);

        connection.Update("erp", "ERP renombrado", target, null, Secret("Second"), true);

        Assert.Equal(4, connection.Revision);
        Assert.Equal(ExternalDatabaseTestStatus.Untested, connection.LastTestStatus);
        Assert.Null(connection.LastTestedAtUtc);
        Assert.Null(connection.LastTestLatencyMs);
        Assert.Null(connection.LastTestErrorCode);
    }

    private static ExternalDatabasePassword Secret(string keyId) => new(keyId, [1], [2], [3]);

    [Theory]
    [InlineData("host")]
    [InlineData("port")]
    [InlineData("database")]
    [InlineData("user")]
    [InlineData("tls")]
    [InlineData("certificate")]
    public void Changing_the_sql_identity_without_a_password_leaves_the_connection_intact(string field)
    {
        var original = new ExternalDatabaseTarget("sql.test", 14330, "catalog", "reader",
            ExternalDatabaseTlsMode.Mandatory, "one.test", 10);
        var changed = field switch
        {
            "host" => original with { Host = "other-sql.test" },
            "port" => original with { Port = 14331 },
            "database" => original with { DatabaseName = "other_catalog" },
            "user" => original with { SqlUserName = "other_reader" },
            "tls" => original with { TlsMode = ExternalDatabaseTlsMode.Strict },
            "certificate" => original with { HostNameInCertificate = "other.test" },
            _ => throw new ArgumentOutOfRangeException(nameof(field)),
        };
        var password = Secret("Original");
        var connection = new ExternalDatabaseConnection(Guid.CreateVersion7(), "original", "Original", original, null, password, true);
        var testedAt = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        connection.RecordTest(testedAt, 12, null);

        var result = connection.Update("changed", "Changed", changed, null, null, false);

        Assert.Equal(ExternalDatabaseErrors.PasswordRequiredForDestination, result.Error);
        Assert.Equal(original, connection.Target);
        Assert.Same(password, connection.Password);
        Assert.Equal("original", connection.Code);
        Assert.Equal("Original", connection.Name);
        Assert.True(connection.IsEnabled);
        Assert.Equal(2, connection.Revision);
        Assert.Equal(ExternalDatabaseTestStatus.Succeeded, connection.LastTestStatus);
        Assert.Equal(testedAt, connection.LastTestedAtUtc);
        Assert.Equal(12, connection.LastTestLatencyMs);
    }

    [Fact]
    public void Changing_the_timeout_reuses_the_password_and_invalidates_the_probe()
    {
        var target = new ExternalDatabaseTarget("sql.test", 14330, "catalog", "reader",
            ExternalDatabaseTlsMode.Mandatory, null, 10);
        var password = Secret("Original");
        var connection = new ExternalDatabaseConnection(Guid.CreateVersion7(), "original", "Original", target, null, password, true);
        connection.RecordTest(new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc), 12, null);

        connection.Update("original", "Original", target with { CommandTimeoutSeconds = 12 }, null, null, true);

        Assert.Equal(12, connection.Target.CommandTimeoutSeconds);
        Assert.Same(password, connection.Password);
        Assert.Equal(3, connection.Revision);
        Assert.Equal(ExternalDatabaseTestStatus.Untested, connection.LastTestStatus);
    }

    [Fact]
    public void Saving_identical_settings_keeps_the_revision()
    {
        var target = Pinned();
        var connection = new ExternalDatabaseConnection(Guid.CreateVersion7(), "erp", "ERP", target, certificate, Secret("First"), true);

        connection.Update("erp", "ERP", target with { }, null, null, true);
        // Uploading the same file again changes nothing either.
        connection.Update("erp", "ERP", target, ExternalDatabaseServerCertificate.Read(certificateFile).Value, null, true);

        Assert.Equal(1, connection.Revision);
    }

    [Fact]
    public void A_pinned_connection_needs_its_certificate_and_only_it_has_one()
    {
        var mandatory = new ExternalDatabaseTarget("sql.test", 14330, "catalog", "reader", ExternalDatabaseTlsMode.Mandatory, null, 10);

        Assert.Throws<ArgumentException>(() =>
            new ExternalDatabaseConnection(Guid.CreateVersion7(), "erp", "ERP", Pinned(), null, Secret("First"), true));
        Assert.Throws<ArgumentException>(() =>
            new ExternalDatabaseConnection(Guid.CreateVersion7(), "erp", "ERP", mandatory, certificate, Secret("First"), true));
    }

    [Fact]
    public void Another_certificate_is_a_new_destination_that_needs_the_password()
    {
        var connection = Tunnel(isEnabled: true);
        var testedAt = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        connection.RecordTest(testedAt, 12, null);
        var renewed = ExternalDatabaseServerCertificateTests.Pinned("CN=sql-norte-renovado");

        var rejected = connection.Update("erp", "ERP", connection.Target, renewed, null, true);

        Assert.Equal(ExternalDatabaseErrors.PasswordRequiredForDestination, rejected.Error);
        Assert.Equal(certificate, connection.ServerCertificate);
        Assert.Equal(2, connection.Revision);
        Assert.Equal(ExternalDatabaseTestStatus.Succeeded, connection.LastTestStatus);

        var replaced = connection.Update("erp", "ERP", connection.Target, renewed, Secret("Second"), true);

        Assert.True(replaced.IsSuccess);
        Assert.Equal(renewed, connection.ServerCertificate);
        Assert.Equal(3, connection.Revision);
        Assert.Equal(ExternalDatabaseTestStatus.Untested, connection.LastTestStatus);
    }

    [Fact]
    public void Editing_a_pinned_connection_keeps_its_certificate_and_its_test()
    {
        var connection = Tunnel(isEnabled: true);
        connection.RecordTest(new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc), 12, null);

        var renamed = connection.Update("erp", "ERP renombrado", connection.Target, null, null, true);

        Assert.True(renamed.IsSuccess);
        Assert.Equal(certificate, connection.ServerCertificate);
        Assert.Equal(ExternalDatabaseTestStatus.Succeeded, connection.LastTestStatus);
    }

    [Fact]
    public void The_pinned_mode_cannot_be_chosen_without_a_certificate()
    {
        var mandatory = new ExternalDatabaseTarget("127.0.0.1", 14330, "erp", "reader", ExternalDatabaseTlsMode.Mandatory, null, 10);
        var connection = new ExternalDatabaseConnection(Guid.CreateVersion7(), "erp", "ERP", mandatory, null, Secret("First"), true);

        var withoutCertificate = connection.Update("erp", "ERP", Pinned(), null, Secret("Second"), true);
        var withCertificate = connection.Update("erp", "ERP", Pinned(), certificate, Secret("Second"), true);

        Assert.Equal(ExternalDatabaseErrors.ServerCertificateRequired, withoutCertificate.Error);
        Assert.True(withCertificate.IsSuccess);
        Assert.Equal(certificate, connection.ServerCertificate);
    }

    [Fact]
    public void Leaving_the_pinned_mode_drops_the_certificate()
    {
        var connection = Tunnel(isEnabled: true);
        var mandatory = connection.Target with { Host = "sql.test", TlsMode = ExternalDatabaseTlsMode.Mandatory };

        var result = connection.Update("erp", "ERP", mandatory, null, Secret("Second"), true);

        Assert.True(result.IsSuccess);
        Assert.Null(connection.ServerCertificate);
        Assert.Equal(ExternalDatabaseTestStatus.Untested, connection.LastTestStatus);
    }

    [Fact]
    public void A_successful_test_lets_the_connection_read_until_it_expires()
    {
        var testedAt = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var connection = Tunnel(isEnabled: true);
        Assert.False(connection.IsReadableAt(testedAt));

        connection.RecordTest(testedAt, 12, null);

        Assert.True(connection.IsReadableAt(testedAt.AddHours(23)));
        Assert.False(connection.IsReadableAt(testedAt + ExternalDatabaseConnection.ReadOnlyVerificationLifetime));
    }

    [Fact]
    public void A_failed_test_or_a_paused_connection_does_not_read()
    {
        var testedAt = new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);
        var failed = Tunnel(isEnabled: true);
        failed.RecordTest(testedAt, 12, ExternalDatabaseErrors.WritePrivilegeDetected.Code);
        var paused = Tunnel(isEnabled: false);
        paused.RecordTest(testedAt, 12, null);

        Assert.False(failed.IsReadableAt(testedAt.AddMinutes(1)));
        Assert.False(paused.IsReadableAt(testedAt.AddMinutes(1)));
    }

    private static readonly byte[] certificateFile = CertificateFile();
    private static readonly ExternalDatabaseServerCertificate certificate = ExternalDatabaseServerCertificate.Read(certificateFile).Value;

    private static ExternalDatabaseTarget Pinned() =>
        new("127.0.0.1", 14330, "erp", "reader", ExternalDatabaseTlsMode.PinnedServerCertificate, null, 10);

    private static ExternalDatabaseConnection Tunnel(bool isEnabled) =>
        new(Guid.CreateVersion7(), "erp", "ERP", Pinned(), certificate, Secret("First"), isEnabled);

    private static byte[] CertificateFile()
    {
        using var created = ExternalDatabaseServerCertificateTests.SelfSigned("CN=sql-norte");
        return created.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Cert);
    }
}
