using System.Net;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

/// <summary>
/// What a SQL Server can do with the login of «Probar conexión» (AB-320, AB-353). SqlClient 6.1.8 follows a routing token
/// from any server it trusts; only the certificate check and the network keep it inside the destination policy.
/// </summary>
public sealed class ExternalDatabaseLoginRedirectTests
{
    [Fact]
    public async Task The_connector_asks_for_neither_read_only_routing_nor_session_recovery()
    {
        await using var server = new FakeTdsServer(new FakeTdsLogin());

        await new ExternalDatabaseProbe(server.Port).TestAsync(
            Pinned(server.Port), server.PinnedCertificate, "reader-password", TestContext.Current.CancellationToken);

        // Read-only intent makes an availability group route the login. Session recovery would log in again on its own.
        Assert.Equal(1, server.Logins);
        Assert.Equal(0, server.ReadOnlyIntents);
        Assert.Equal(0, server.SessionRecoveryRequests);
    }

    [Fact]
    public async Task A_server_with_another_certificate_never_receives_the_login()
    {
        await using var routed = new CountingTcpListener();
        await using var server = new FakeTdsServer(new FakeTdsLogin(RouteTo: new DnsEndPoint("127.0.0.1", routed.Port)));

        var result = await new ExternalDatabaseProbe(server.Port).TestAsync(
            Pinned(server.Port), TestServerCertificates.Other(), "reader-password", TestContext.Current.CancellationToken);

        // The pinned certificate is checked during the TLS handshake, before the login travels (AB-353).
        Assert.Equal(ExternalDatabaseErrors.ServerCertificateMismatch, result.Error);
        Assert.Equal(0, server.Logins);
        Assert.Equal(0, routed.Connections);
    }

    [Fact]
    public async Task A_server_without_a_trusted_certificate_cannot_route_the_login()
    {
        await using var routed = new CountingTcpListener();
        await using var server = new FakeTdsServer(new FakeTdsLogin(RouteTo: new DnsEndPoint("127.0.0.1", routed.Port)));

        var result = await new ExternalDatabaseProbe(server.Port).TestAsync(
            Target(server.Port, ExternalDatabaseTlsMode.Mandatory), null, "reader-password", TestContext.Current.CancellationToken);

        Assert.Equal(ExternalDatabaseErrors.Unavailable, result.Error);
        Assert.Equal(0, server.Logins);
        Assert.Equal(0, routed.Connections);
    }

    [Fact]
    public async Task Only_the_server_with_the_pinned_certificate_can_route_the_login_outside_the_destination_policy()
    {
        await using var routed = new CountingTcpListener();
        await using var server = new FakeTdsServer(new FakeTdsLogin(RouteTo: new DnsEndPoint("127.0.0.1", routed.Port)));

        var result = await new ExternalDatabaseProbe(server.Port).TestAsync(
            Pinned(server.Port), server.PinnedCertificate, "reader-password", TestContext.Current.CancellationToken);

        // SqlClient has no option to refuse it. Only the key of the pinned certificate opens that door; the network of
        // the Api contains it (ADR 0041, AB-320).
        Assert.Equal(ExternalDatabaseErrors.Unavailable, result.Error);
        Assert.Equal(1, server.Logins);
        Assert.True(routed.Connections > 0);
    }

    private static ExternalDatabaseTarget Pinned(int port) => Target(port, ExternalDatabaseTlsMode.PinnedServerCertificate);

    private static ExternalDatabaseTarget Target(int port, ExternalDatabaseTlsMode tlsMode) =>
        new("127.0.0.1", port, "erp", "reader", tlsMode, null, 3);
}
