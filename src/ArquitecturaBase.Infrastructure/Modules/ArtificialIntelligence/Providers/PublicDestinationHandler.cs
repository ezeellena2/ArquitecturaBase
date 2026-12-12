using System.Net;
using System.Net.Sockets;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers;

/// <summary>
/// ADR 0046: the connection to a URL the administrator saved (a compatible service). It resolves the name at each connection, refuses it if
/// any address is not public (loopback, private, link-local, shared, documentation, multicast, IPv6 outside global unicast) and connects
/// to the address it validated, so a name that changes its answer (DNS rebinding) cannot reach an internal service. No redirects, proxy or
/// cookies: the key never follows a redirect. The rule is the same as the MCP module's, kept here because modules do not import each other.
/// </summary>
internal static class PublicDestinationHandler
{
    internal static SocketsHttpHandler Create() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
        ConnectTimeout = AiAssistantProvidersRegistration.ConnectTimeout,
        ConnectCallback = ConnectAsync,
    };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var destination = context.DnsEndPoint;
        var addresses = IPAddress.TryParse(destination.Host, out var literal)
            ? [literal]
            : await Dns.GetHostAddressesAsync(destination.Host, cancellationToken);
        if (addresses.Length == 0 || addresses.Any(address => !IsPublic(address))) throw new BlockedDestinationException();
        var socket = new Socket(addresses[0].AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses[0], destination.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static bool IsPublic(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var (first, second, third) = (bytes[0], bytes[1], bytes[2]);
            return first is not (0 or 10 or 127 or >= 224)
                && !(first == 100 && second is >= 64 and <= 127)
                && !(first == 169 && second == 254)
                && !(first == 172 && second is >= 16 and <= 31)
                && !(first == 192 && (second == 168 || (second == 0 && third is 0 or 2) || (second == 88 && third == 99)))
                && !(first == 198 && (second is 18 or 19 || (second == 51 && third == 100)))
                && !(first == 203 && second == 0 && third == 113);
        }
        return address.AddressFamily == AddressFamily.InterNetworkV6
            && bytes[0] is >= 0x20 and <= 0x3f
            && !(bytes[0] == 0x20 && bytes[1] == 0x02)
            && !(bytes[0] == 0x20 && bytes[1] == 0x01 && (bytes[2] <= 0x01 || (bytes[2] == 0x0d && bytes[3] == 0xb8)))
            && !(bytes[0] == 0x3f && bytes[1] == 0xff && (bytes[2] & 0xf0) == 0);
    }
}

/// <summary>The saved URL resolved to an address that is not public: nothing was sent.</summary>
internal sealed class BlockedDestinationException() : IOException("The provider destination is not a public address.");
