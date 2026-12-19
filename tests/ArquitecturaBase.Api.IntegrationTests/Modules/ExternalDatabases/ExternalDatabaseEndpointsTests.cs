using System.Net;
using System.Net.Http.Json;
using System.Text;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

[Collection(ApiTestGroup.Name)]
public sealed class ExternalDatabaseEndpointsTests(ApiFactory factory)
{
    private const string Route = "/api/external-databases";
    private const string TestPassword = "integration-test-value";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_manager_can_save_list_probe_update_and_delete_a_connection_without_exposing_its_password()
    {
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester>(new RejectingProbe()))));
        using var client = host.CreateClient();
        await AuthenticateAsync(client, [ExternalDatabasesPermissions.Manage]);

        var code = "sql-" + Guid.NewGuid().ToString("N");
        var body = new SaveBody(code, TestPassword);
        using var created = await client.PostAsJsonAsync(Route, body, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var row = await created.ReadJsonAsync();
        var id = row.GetProperty("id").GetGuid();
        var path = Route + "/" + id;
        Assert.Equal(path, created.Headers.Location?.AbsolutePath);
        Assert.Equal("Untested", row.GetProperty("lastTestStatus").GetString());
        Assert.DoesNotContain("password", row.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(TestPassword, row.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain("BEGIN CERTIFICATE", row.GetRawText(), StringComparison.Ordinal);
        await CaptureAsync(created, "created");

        using var scope = host.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var persisted = await context.Set<ExternalDatabaseConnection>().AsNoTracking().SingleAsync(item => item.Id == id, Ct);
        Assert.NotEqual(Encoding.UTF8.GetBytes(TestPassword), persisted.Password.Ciphertext);
        Assert.Equal(12, persisted.Password.Nonce.Length);
        Assert.Equal(16, persisted.Password.Tag.Length);

        using var duplicate = await client.PostAsJsonAsync(Route, body, Ct);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(ExternalDatabaseErrors.CodeInUse.Code, (await duplicate.ReadJsonAsync()).GetProperty("code").GetString());

        using var tested = await client.PostAsync(path + "/test", null, Ct);
        Assert.Equal(HttpStatusCode.OK, tested.StatusCode);
        var testedRow = await tested.ReadJsonAsync();
        Assert.Equal("Failed", testedRow.GetProperty("lastTestStatus").GetString());
        Assert.Equal(ExternalDatabaseErrors.WritePrivilegeDetected.Code, testedRow.GetProperty("lastTestErrorCode").GetString());
        Assert.True(testedRow.GetProperty("lastTestLatencyMs").GetInt32() >= 0);
        await CaptureAsync(tested, "test-failed");

        using var list = await client.GetAsync(Route + "?status=failed&search=" + code + "&sort=-destination", Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var listed = Assert.Single((await list.ReadJsonAsync()).GetProperty("items").EnumerateArray());
        Assert.Equal(id, listed.GetProperty("id").GetGuid());
        await CaptureAsync(list, "list");

        using var stale = await client.PutAsJsonAsync(path, body with { Password = null, ExpectedRevision = 1 }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        await CaptureAsync(stale, "revision-conflict");
        using var updated = await client.PutAsJsonAsync(path, body with
        {
            Password = null,
            Name = "Renamed database",
            IsEnabled = false,
            ExpectedRevision = testedRow.GetProperty("revision").GetInt64(),
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        Assert.Equal("Failed", (await updated.ReadJsonAsync()).GetProperty("lastTestStatus").GetString());
        var updatedRecord = await context.Set<ExternalDatabaseConnection>().AsNoTracking().SingleAsync(item => item.Id == id, Ct);
        Assert.Equal(persisted.Password.Ciphertext, updatedRecord.Password.Ciphertext);

        using var other = host.CreateClient();
        await AuthenticateAsync(other, [ExternalDatabasesPermissions.Manage]);
        var previousRevision = testedRow.GetProperty("revision").GetInt64();
        using var staleDelete = await other.DeleteAsync($"{path}?expectedRevision={previousRevision}", Ct);
        Assert.Equal(HttpStatusCode.Conflict, staleDelete.StatusCode);
        Assert.Equal(ExternalDatabaseErrors.RevisionConflict.Code, (await staleDelete.ReadJsonAsync()).GetProperty("code").GetString());
        using var missingRevision = await other.DeleteAsync(path, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, missingRevision.StatusCode);
        using var fetched = await client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.OK, fetched.StatusCode);
        Assert.False((await fetched.ReadJsonAsync()).GetProperty("isEnabled").GetBoolean());
        using var deleted = await client.DeleteAsync($"{path}?expectedRevision={updatedRecord.Revision}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var gone = await client.GetAsync(path, Ct);
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
    }

    [Fact]
    public async Task A_probe_only_receives_the_password_saved_for_its_sql_destination()
    {
        const string replacementPassword = "replacement-test-value";
        var probe = new RecordingProbe();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester>(probe))));
        using var client = host.CreateClient();
        await AuthenticateAsync(client, [ExternalDatabasesPermissions.Manage]);
        var original = new SaveBody("sql-" + Guid.NewGuid().ToString("N"), TestPassword);
        using var created = await client.PostAsJsonAsync(Route, original, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();
        var path = Route + "/" + id;
        var changed = original with { Port = 14331, Name = "Changed destination", Password = null, ExpectedRevision = 1 };

        using var stale = await client.PutAsJsonAsync(path, changed with { ExpectedRevision = 2 }, Ct);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(ExternalDatabaseErrors.RevisionConflict.Code, (await stale.ReadJsonAsync()).GetProperty("code").GetString());

        using var rejected = await client.PutAsJsonAsync(path, changed, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var problem = await rejected.ReadJsonAsync();
        Assert.Equal("ExternalDatabases.Connection.PasswordRequiredForDestination", problem.GetProperty("code").GetString());
        Assert.NotEmpty(problem.GetProperty("errors").GetProperty("password").EnumerateArray());
        Assert.DoesNotContain(TestPassword, problem.GetRawText(), StringComparison.Ordinal);
        await CaptureAsync(rejected, "password-required-for-destination");

        using var afterRejection = await client.GetAsync(path, Ct);
        var current = await afterRejection.ReadJsonAsync();
        Assert.Equal(1, current.GetProperty("revision").GetInt64());
        Assert.Equal(original.Port, current.GetProperty("port").GetInt32());
        Assert.Equal(original.Name, current.GetProperty("name").GetString());
        Assert.Empty(probe.Calls);
        using var originalTest = await client.PostAsync(path + "/test", null, Ct);
        Assert.Equal(HttpStatusCode.OK, originalTest.StatusCode);
        var lastProbe = Assert.Single(probe.Calls);
        var keyRing = host.Services.GetRequiredService<ExternalDatabasesKeyRing>();
        using var first = keyRing.Open(id, lastProbe.Password);
        Assert.NotNull(first);
        Assert.Equal(TestPassword, new NetworkCredential(string.Empty, first).Password);
        Assert.Equal(original.Port, lastProbe.Target.Port);

        using var updated = await client.PutAsJsonAsync(path, changed with { Password = replacementPassword, ExpectedRevision = 2 }, Ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var updatedRow = await updated.ReadJsonAsync();
        Assert.Equal(3, updatedRow.GetProperty("revision").GetInt64());
        Assert.Equal("Untested", updatedRow.GetProperty("lastTestStatus").GetString());
        Assert.DoesNotContain(replacementPassword, updatedRow.GetRawText(), StringComparison.Ordinal);
        using var newTest = await client.PostAsync(path + "/test", null, Ct);
        Assert.Equal(HttpStatusCode.OK, newTest.StatusCode);
        Assert.Equal(2, probe.Calls.Count);
        lastProbe = probe.Calls[1];
        Assert.Equal(changed.Port, lastProbe.Target.Port);
        using var second = keyRing.Open(id, lastProbe.Password);
        Assert.NotNull(second);
        Assert.Equal(replacementPassword, new NetworkCredential(string.Empty, second).Password);
        Assert.NotEqual(Encoding.UTF8.GetBytes(replacementPassword), lastProbe.Password.Ciphertext);

        var revision = (await newTest.ReadJsonAsync()).GetProperty("revision").GetInt64();
        using var deleted = await client.DeleteAsync($"{path}?expectedRevision={revision}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task A_pinned_connection_keeps_its_certificate_and_another_one_needs_the_password()
    {
        var probe = new RecordingProbe();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester>(probe))));
        using var client = host.CreateClient();
        await AuthenticateAsync(client, [ExternalDatabasesPermissions.Manage]);
        var body = new SaveBody("pinned-" + Guid.NewGuid().ToString("N"), TestPassword);
        using var created = await client.PostAsJsonAsync(Route, body, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var row = await created.ReadJsonAsync();
        var saved = row.GetProperty("serverCertificate");
        Assert.Equal(DefaultCertificate.Thumbprint, saved.GetProperty("thumbprint").GetString());
        Assert.Equal("localhost", saved.GetProperty("subject").GetString());
        Assert.Equal(DefaultCertificate.NotAfterUtc, saved.GetProperty("notAfterUtc").GetDateTime().ToUniversalTime());
        var path = Route + "/" + row.GetProperty("id").GetGuid();

        // Without a file the saved certificate stays, and so does the password.
        using var renamed = await client.PutAsJsonAsync(path, body with
        {
            ServerCertificate = null,
            Password = null,
            Name = "Renamed pinned database",
            ExpectedRevision = 1,
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(DefaultCertificate.Thumbprint,
            (await renamed.ReadJsonAsync()).GetProperty("serverCertificate").GetProperty("thumbprint").GetString());

        // Another certificate is another destination: the stored password does not go to it.
        var renewed = ExternalDatabaseServerCertificate.Read(Convert.FromBase64String(OtherCertificateFile)).Value;
        using var rejected = await client.PutAsJsonAsync(path, body with
        {
            ServerCertificate = OtherCertificateFile,
            Password = null,
            ExpectedRevision = 2,
        }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var problem = await rejected.ReadJsonAsync();
        Assert.Equal(ExternalDatabaseErrors.PasswordRequiredForDestination.Code, problem.GetProperty("code").GetString());
        Assert.NotEmpty(problem.GetProperty("errors").GetProperty("password").EnumerateArray());

        using var replaced = await client.PutAsJsonAsync(path, body with
        {
            ServerCertificate = OtherCertificateFile,
            Password = "replacement-test-value",
            ExpectedRevision = 2,
        }, Ct);
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        Assert.Equal(renewed.Thumbprint, (await replaced.ReadJsonAsync()).GetProperty("serverCertificate").GetProperty("thumbprint").GetString());
        using var tested = await client.PostAsync(path + "/test", null, Ct);
        Assert.Equal(HttpStatusCode.OK, tested.StatusCode);
        Assert.Equal(renewed, Assert.Single(probe.Calls).ServerCertificate);

        // Only the pinned mode takes a certificate.
        using var notPinned = await client.PutAsJsonAsync(path, body with
        {
            TlsMode = "Mandatory",
            ServerCertificate = OtherCertificateFile,
            Password = "replacement-test-value",
            ExpectedRevision = 3,
        }, Ct);
        Assert.Equal(HttpStatusCode.BadRequest, notPinned.StatusCode);
        Assert.NotEmpty((await notPinned.ReadJsonAsync()).GetProperty("errors").GetProperty("serverCertificate").EnumerateArray());

        var revision = (await tested.ReadJsonAsync()).GetProperty("revision").GetInt64();
        using var deleted = await client.DeleteAsync($"{path}?expectedRevision={revision}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Theory]
    [InlineData(null, "ExternalDatabases.Connection.ServerCertificateRequired")]
    [InlineData("bm90IGEgY2VydGlmaWNhdGU=", "ExternalDatabases.Connection.ServerCertificateUnreadable")]
    [InlineData("not base64", "ExternalDatabases.Connection.ServerCertificateUnreadable")]
    public async Task A_pinned_connection_cannot_be_saved_without_a_readable_certificate(string? file, string code)
    {
        using var client = factory.CreateClient();
        await AuthenticateAsync(client, [ExternalDatabasesPermissions.Manage]);

        using var response = await client.PostAsJsonAsync(Route,
            new SaveBody("unpinned-" + Guid.NewGuid().ToString("N"), TestPassword) { ServerCertificate = file }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.ReadJsonAsync();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.NotEmpty(problem.GetProperty("errors").GetProperty("serverCertificate").EnumerateArray());
    }

    [Fact]
    public async Task The_dialog_reads_a_certificate_file_before_saving_it()
    {
        using var client = factory.CreateClient();
        await AuthenticateAsync(client, [ExternalDatabasesPermissions.Manage]);

        using var read = await client.PostAsJsonAsync(Route + "/server-certificate/inspection", new { content = DefaultCertificateFile }, Ct);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var certificate = await read.ReadJsonAsync();
        Assert.Equal(DefaultCertificate.Thumbprint, certificate.GetProperty("thumbprint").GetString());
        Assert.Equal("localhost", certificate.GetProperty("subject").GetString());
        await CaptureAsync(read, "server-certificate");

        var (withKey, key) = TestServerCertificates.Create();
        using (withKey)
        using (key)
        {
            var pemWithKey = withKey.ExportCertificatePem() + "\n" + key.ExportPkcs8PrivateKeyPem();
            using var rejected = await client.PostAsJsonAsync(Route + "/server-certificate/inspection",
                new { content = Convert.ToBase64String(Encoding.ASCII.GetBytes(pemWithKey)) }, Ct);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            var problem = await rejected.ReadJsonAsync();
            Assert.Equal(ExternalDatabaseErrors.ServerCertificateUnreadable.Code, problem.GetProperty("code").GetString());
            Assert.NotEmpty(problem.GetProperty("errors").GetProperty("serverCertificate").EnumerateArray());
            await CaptureAsync(rejected, "server-certificate-unreadable");
        }
    }

    [Theory]
    [InlineData("GET", "", false)]
    [InlineData("GET", "/{id}", false)]
    [InlineData("POST", "", true)]
    [InlineData("POST", "/server-certificate/inspection", true)]
    [InlineData("PUT", "/{id}", true)]
    [InlineData("POST", "/{id}/test", true)]
    [InlineData("DELETE", "/{id}", true)]
    public async Task Routes_require_a_session_and_the_corresponding_permission(string method, string suffix, bool writes)
    {
        var path = Route + suffix.Replace("{id}", Guid.NewGuid().ToString(), StringComparison.Ordinal);
        using var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(anonymous, method, path));
        using var nobody = factory.CreateClient();
        await AuthenticateAsync(nobody, []);
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(nobody, method, path));
        if (writes)
        {
            using var reader = factory.CreateClient();
            await AuthenticateAsync(reader, [ExternalDatabasesPermissions.Read]);
            Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(reader, method, path));
        }
    }

    [Theory]
    [InlineData("169.254.169.254", 14330, "Mandatory")]
    [InlineData("127.0.0.1", 14329, "PinnedServerCertificate")]
    [InlineData("127.0.0.1", 14400, "PinnedServerCertificate")]
    [InlineData("localhost", 14330, "Mandatory")]
    [InlineData("sql.example.com", 14330, "PinnedServerCertificate")]
    public async Task Destination_policy_rejects_disallowed_addresses_and_tls_combinations(string host, int port, string tlsMode)
    {
        using var client = factory.CreateClient();
        await AuthenticateAsync(client, [ExternalDatabasesPermissions.Manage]);
        using var response = await client.PostAsJsonAsync(Route, new SaveBody("external-db-rejected", TestPassword)
        {
            Host = host,
            Port = port,
            TlsMode = tlsMode,
            ServerCertificate = tlsMode == "PinnedServerCertificate" ? DefaultCertificateFile : null,
        }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(TestPassword, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        if (host == "127.0.0.1")
        {
            var message = (await response.ReadJsonAsync()).GetProperty("errors").GetProperty("port")[0].GetString();
            Assert.Contains("14330", message, StringComparison.Ordinal);
            Assert.Contains("14399", message, StringComparison.Ordinal);
        }

        if (host == "127.0.0.1" && port == 14329)
        {
            await CaptureAsync(response, "port-not-allowed");
        }
    }

    [Fact]
    public async Task A_test_result_cannot_overwrite_an_edit_saved_while_the_probe_is_running()
    {
        var probe = new PendingProbe();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester>(probe))));
        using var client = host.CreateClient();
        await AuthenticateAsync(client, [ExternalDatabasesPermissions.Manage]);
        var body = new SaveBody("race-" + Guid.NewGuid().ToString("N"), TestPassword);
        using var created = await client.PostAsJsonAsync(Route, body, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var path = Route + "/" + (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        var pendingResponse = client.PostAsync(path + "/test", null, Ct);
        try
        {
            await probe.Started.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
            using var updated = await client.PutAsJsonAsync(path, body with
            {
                Port = 14331,
                Password = "updated-integration-test-value",
                ExpectedRevision = 1,
            }, Ct);
            Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        }
        finally
        {
            probe.Complete.TrySetResult();
        }

        using var tested = await pendingResponse;
        Assert.Equal(HttpStatusCode.Conflict, tested.StatusCode);
        using var fetched = await client.GetAsync(path, Ct);
        var row = await fetched.ReadJsonAsync();
        Assert.Equal(14331, row.GetProperty("port").GetInt32());
        Assert.Equal("Untested", row.GetProperty("lastTestStatus").GetString());
        var revision = row.GetProperty("revision").GetInt64();
        using var deleted = await client.DeleteAsync($"{path}?expectedRevision={revision}", Ct);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
    }

    [Fact]
    public async Task Connection_tests_are_limited_per_operator()
    {
        using var client = factory.CreateClient();
        await AuthenticateAsync(client, [ExternalDatabasesPermissions.Manage]);
        var path = Route + "/" + Guid.NewGuid() + "/test";
        for (var attempt = 0; attempt < 6; attempt++)
        {
            using var response = await client.PostAsync(path, null, Ct);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var limited = await client.PostAsync(path, null, Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.Headers.RetryAfter);
    }

    private async Task AuthenticateAsync(HttpClient client, IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "external-db-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("external-db")).Value, null, false, null, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string method, string path)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        using var result = await client.SendAsync(request, Ct);
        return result.StatusCode;
    }

    private static async Task CaptureAsync(HttpResponseMessage response, string name)
    {
        var output = Environment.GetEnvironmentVariable("EXTERNAL_DATABASES_HTTP_OUTPUT");
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            await File.WriteAllBytesAsync(Path.Combine(output, name + ".json"), await response.Content.ReadAsByteArrayAsync(Ct), Ct);
        }
    }

    // The certificate files an administrator uploads, in base64 as the dialog sends them.
    private static readonly string DefaultCertificateFile = CertificateFile("CN=localhost");
    private static readonly string OtherCertificateFile = CertificateFile("CN=localhost");
    private static readonly ExternalDatabaseServerCertificate DefaultCertificate =
        ExternalDatabaseServerCertificate.Read(Convert.FromBase64String(DefaultCertificateFile)).Value;

    private static string CertificateFile(string subject)
    {
        var (certificate, key) = TestServerCertificates.Create(subject);
        using (certificate)
        using (key)
        {
            return Convert.ToBase64String(TestServerCertificates.File(certificate));
        }
    }

    private sealed record SaveBody(string Code, string? Password)
    {
        public string Name { get; init; } = "Integration database";
        public string Host { get; init; } = "127.0.0.1";
        public int Port { get; init; } = 14330;
        public string DatabaseName { get; init; } = "erp";
        public string SqlUserName { get; init; } = "reader";
        public string TlsMode { get; init; } = "PinnedServerCertificate";
        public string? ServerCertificate { get; init; } = DefaultCertificateFile;
        public bool IsEnabled { get; init; } = true;
        public long? ExpectedRevision { get; init; }

        public override string ToString() => "SaveBody { [REDACTED] }";
    }

    private sealed class RejectingProbe : IExternalDatabaseTester
    {
        public Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken) =>
            Task.FromResult<Result>(ExternalDatabaseErrors.WritePrivilegeDetected);
    }

    private sealed class PendingProbe : IExternalDatabaseTester
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Complete { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            await Complete.Task.WaitAsync(cancellationToken);
            return Result.Success();
        }
    }

    private sealed class RecordingProbe : IExternalDatabaseTester
    {
        public List<ExternalDatabaseTestRow> Calls { get; } = [];

        public Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken)
        {
            Calls.Add(connection);
            return Task.FromResult(Result.Success());
        }
    }
}
