using System.Net;
using System.Net.Sockets;

namespace ArquitecturaBase.Infrastructure.Modules.Mcp.Transport;

internal static class McpAddressPolicy
{
    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        UseProxy = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        MaxResponseHeadersLength = 32,
        MaxResponseDrainSize = 0,
        ConnectCallback = ConnectAsync,
    };

    private static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken)
    {
        var destination = context.DnsEndPoint;
        var addresses = IPAddress.TryParse(destination.Host, out var address)
            ? new[] { address }
            : await Dns.GetHostAddressesAsync(destination.Host, cancellationToken);

        return await ConnectResolvedAsync(addresses, destination.Port, ConnectSocketAsync, cancellationToken);
    }

    internal static async ValueTask<Stream> ConnectResolvedAsync(IPAddress[] addresses, int port,
        Func<IPEndPoint, CancellationToken, ValueTask<Stream>> connect, CancellationToken cancellationToken)
    {
        if (addresses.Length == 0 || addresses.Any(candidate => !IsPublic(candidate)))
        {
            throw new McpBlockedDestinationException();
        }

        for (var i = 0; ; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                return await connect(new IPEndPoint(addresses[i], port), cancellationToken);
            }
            catch (SocketException)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (i == addresses.Length - 1)
                {
                    throw;
                }
            }
        }
    }

    internal static async ValueTask<Stream> ConnectSocketAsync(IPEndPoint endpoint, CancellationToken cancellationToken)
    {
        var socket = new Socket(endpoint.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            socket.NoDelay = true;
            await socket.ConnectAsync(endpoint, cancellationToken);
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
        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var first = bytes[0];
            var second = bytes[1];
            var third = bytes[2];
            return first is not (0 or 10 or 127 or >= 224)
                && !(first == 100 && second is >= 64 and <= 127)
                && !(first == 169 && second == 254)
                && !(first == 172 && second is >= 16 and <= 31)
                && !(first == 192 && (second == 168 || (second == 0 && third is 0 or 2) || (second == 88 && third == 99)))
                && !(first == 198 && (second is 18 or 19 || (second == 51 && third == 100)))
                && !(first == 203 && second == 0 && third == 113);
        }

        // Admit global unicast only. Reject tunneling, mapped and reserved/documentation prefixes.
        return address.AddressFamily == AddressFamily.InterNetworkV6 && !address.IsIPv4MappedToIPv6
            && bytes[0] is >= 0x20 and <= 0x3f
            && !(bytes[0] == 0x20 && bytes[1] == 0x02)
            && !(bytes[0] == 0x20 && bytes[1] == 0x01 &&
                (bytes[2] <= 0x01 || (bytes[2] == 0x0d && bytes[3] == 0xb8)))
            && !(bytes[0] == 0x3f && bytes[1] == 0xff && (bytes[2] & 0xf0) == 0);
    }
}

internal sealed class McpBlockedDestinationException() : IOException("The MCP destination is not public.");
