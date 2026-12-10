using System.Net;
using System.Net.Sockets;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

internal sealed class ExternalDatabaseTargetPolicy(IOptions<ExternalDatabaseTargetOptions> options,
    IConfiguration configuration, IHostEnvironment environment) : IExternalDatabaseTargetPolicy
{
    private static readonly IPAddress metadataService = IPAddress.Parse("169.254.169.254");

    public (int Start, int End) TunnelPortRange => options.Value.PortRange()!.Value;

    public async Task<Result> ValidateAsync(ExternalDatabaseTarget target, CancellationToken cancellationToken) =>
        await ResolveAsync(target, cancellationToken);

    internal async Task<Result<IPAddress>> ResolveAsync(ExternalDatabaseTarget target, CancellationToken cancellationToken)
    {
        var host = target.Host;
        if (!ExternalDatabaseConnection.IsValidHost(host) || target.Port is < 1 or > 65535 ||
            !ExternalDatabaseConnection.CanUseTls(host, target.TlsMode, target.HostNameInCertificate) ||
            !IsAllowed(host, target.Port))
        {
            return ExternalDatabaseErrors.DestinationNotAllowed;
        }

        var reserved = GetReservedEndpoints().Where(endpoint => endpoint.Port == target.Port).ToArray();
        if (reserved.Any(endpoint => SameHost(endpoint.Host, host)))
        {
            return ExternalDatabaseErrors.DestinationNotAllowed;
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            var addresses = await ResolveHostAsync(host, deadline.Token);
            var protectedAddresses = new HashSet<IPAddress> { metadataService };
            foreach (var endpoint in reserved)
            {
                protectedAddresses.UnionWith(await ResolveHostAsync(endpoint.Host, deadline.Token));
            }

            if (addresses.Any(protectedAddresses.Contains))
            {
                return ExternalDatabaseErrors.DestinationNotAllowed;
            }

            // Pin the validated address for this test. SqlClient still uses the configured name for certificate validation.
            return addresses.FirstOrDefault() is { } address ? address : ExternalDatabaseErrors.Unavailable;
        }
        catch (SocketException)
        {
            return ExternalDatabaseErrors.Unavailable;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ExternalDatabaseErrors.Unavailable;
        }
    }

    private bool IsAllowed(string host, int port)
    {
        if (environment.IsDevelopment())
        {
            return true;
        }

        var settings = options.Value;
        var range = TunnelPortRange;
        return host == "127.0.0.1"
            ? port >= range.Start && port <= range.End
            : settings.AllowedHosts.Contains(host, StringComparer.OrdinalIgnoreCase);
    }

    private IEnumerable<(string Host, int Port)> GetReservedEndpoints()
    {
        var database = configuration.GetConnectionString(DependencyInjection.DatabaseConnectionName);
        if (!string.IsNullOrWhiteSpace(database))
        {
            var source = new NpgsqlConnectionStringBuilder(database);
            foreach (var server in source.Host!.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                if (IPEndPoint.TryParse(server, out var endpoint) &&
                    (server.StartsWith('[') || server.Count(c => c == ':') == 1))
                {
                    yield return (endpoint.Address.ToString(), endpoint.Port == 0 ? source.Port : endpoint.Port);
                }
                else if (server.LastIndexOf(':') is var separator && separator > 0 &&
                    server.Count(c => c == ':') == 1 && int.TryParse(server.AsSpan(separator + 1), out var port))
                {
                    yield return (server[..separator], port);
                }
                else
                {
                    yield return (server.Trim('[', ']'), source.Port);
                }
            }
        }

        foreach (var endpoint in CachingRegistration.GetConfiguredEndpoints(configuration))
        {
            yield return endpoint;
        }
    }

    private static bool SameHost(string left, string right) =>
        left.TrimEnd('.').Equals(right.TrimEnd('.'), StringComparison.OrdinalIgnoreCase);

    private static async Task<IPAddress[]> ResolveHostAsync(string host, CancellationToken cancellationToken)
    {
        var results = IPAddress.TryParse(host, out var address)
            ? new[] { address }
            : await Dns.GetHostAddressesAsync(host, cancellationToken);
        return [.. results.Select(ip => ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip)];
    }
}
