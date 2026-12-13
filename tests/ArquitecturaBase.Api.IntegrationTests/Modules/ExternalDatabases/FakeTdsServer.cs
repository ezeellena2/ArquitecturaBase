using System.Buffers.Binary;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

/// <summary>Where the fake server routes the login, if anywhere.</summary>
internal sealed record FakeTdsLogin(DnsEndPoint? RouteTo = null);

/// <summary>
/// A TDS 7.4 server on loopback that accepts any login over TLS, with a self-signed certificate. It answers the login,
/// with a routing token if the test asks for one, and closes the connection.
/// </summary>
internal sealed class FakeTdsServer : IAsyncDisposable
{
    private const byte PreLogin = 0x12;
    private const byte Response = 0x04;
    private const byte SessionRecovery = 0x01;

    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly X509Certificate2 certificate = CreateCertificate();
    private readonly CancellationTokenSource stopping = new();
    private readonly FakeTdsLogin login;
    private readonly Task accepting;
    private int logins;
    private int readOnlyIntents;
    private int sessionRecoveryRequests;

    public FakeTdsServer(FakeTdsLogin login)
    {
        this.login = login;
        listener.Start();
        accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    /// <summary>Its own certificate, as a pinned connection keeps it.</summary>
    public ExternalDatabaseServerCertificate PinnedCertificate => TestServerCertificates.Pin(certificate);
    public int Logins => Volatile.Read(ref logins);
    public int ReadOnlyIntents => Volatile.Read(ref readOnlyIntents);
    public int SessionRecoveryRequests => Volatile.Read(ref sessionRecoveryRequests);

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        listener.Dispose();
        await accepting;
        certificate.Dispose();
        stopping.Dispose();
    }

    private async Task AcceptAsync()
    {
        var sessions = new List<Task>();
        try
        {
            while (true)
            {
                var client = await listener.AcceptTcpClientAsync(stopping.Token);
                sessions.Add(ServeAsync(client));
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The test ended.
        }

        await Task.WhenAll(sessions);
    }

    private async Task ServeAsync(TcpClient client)
    {
        using var session = client;
        try
        {
            var network = session.GetStream();
            await ReadMessageAsync(network, stopping.Token);
            await network.WriteAsync(Packet(Response, PreLoginResponse()), stopping.Token);

            // TDS 7.x carries the TLS handshake inside PRELOGIN packets. After it, TLS records travel bare on the socket.
            var framing = new TdsHandshakeStream(network);
            await using var tls = new SslStream(framing, leaveInnerStreamOpen: true);
            await tls.AuthenticateAsServerAsync(new SslServerAuthenticationOptions
            {
                ServerCertificate = certificate,
                EnabledSslProtocols = SslProtocols.Tls12,
            }, stopping.Token);
            framing.Handshaking = false;

            var request = await ReadMessageAsync(tls, stopping.Token);
            if (request is null)
            {
                return;
            }

            Interlocked.Increment(ref logins);
            if ((request[26] & 0x20) != 0)
            {
                Interlocked.Increment(ref readOnlyIntents);
            }

            if (RequestsFeature(request, SessionRecovery))
            {
                Interlocked.Increment(ref sessionRecoveryRequests);
            }

            await tls.WriteAsync(Packet(Response, LoginResponse()), stopping.Token);
            await tls.FlushAsync(stopping.Token);
        }
        catch (Exception exception) when (exception is IOException or AuthenticationException or SocketException
            or OperationCanceledException or ObjectDisposedException)
        {
            // The client gave up, for example after rejecting the certificate.
        }
    }

    private static byte[] PreLoginResponse() =>
    [
        0x00, 0x00, 0x0B, 0x00, 0x06, // VERSION: 6 bytes at offset 11.
        0x01, 0x00, 0x11, 0x00, 0x01, // ENCRYPTION: 1 byte at offset 17.
        0xFF,
        0x10, 0x00, 0x00, 0x01, 0x00, 0x00, // SQL Server 16.0.1.
        0x01, // ENCRYPT_ON.
    ];

    private byte[] LoginResponse()
    {
        var tokens = new List<byte>();
        // Every SQL Server sends its collation. SqlClient writes nvarchar parameters with it.
        AddToken(tokens, 0xE3, [7, 5, 0x09, 0x04, 0xD0, 0x00, 0x34, 0]); // SQL_Latin1_General_CP1_CI_AS.
        var program = Encoding.Unicode.GetBytes("Fake");
        var acknowledgement = new List<byte> { 0x01, 0x74, 0x00, 0x00, 0x04, (byte)(program.Length / 2) }; // TDS 7.4.
        acknowledgement.AddRange(program);
        acknowledgement.AddRange([16, 0, 0, 1]);
        AddToken(tokens, 0xAD, acknowledgement);

        if (login.RouteTo is { } route)
        {
            var routing = new List<byte> { 0x00 }; // TCP.
            AddUInt16(routing, route.Port);
            AddUInt16(routing, route.Host.Length);
            routing.AddRange(Encoding.Unicode.GetBytes(route.Host));
            var change = new List<byte> { 20 };
            AddUInt16(change, routing.Count);
            change.AddRange(routing);
            AddUInt16(change, 0);
            AddToken(tokens, 0xE3, change);
        }

        tokens.AddRange([0xFD, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]); // DONE.
        return [.. tokens];
    }

    private static bool RequestsFeature(byte[] login, byte feature)
    {
        int extension = BinaryPrimitives.ReadUInt16LittleEndian(login.AsSpan(56));
        if (extension == 0 || BinaryPrimitives.ReadUInt16LittleEndian(login.AsSpan(58)) != 4)
        {
            return false;
        }

        var offset = (int)BinaryPrimitives.ReadUInt32LittleEndian(login.AsSpan(extension));
        while (offset < login.Length && login[offset] != 0xFF)
        {
            if (login[offset] == feature)
            {
                return true;
            }

            offset += 5 + (int)BinaryPrimitives.ReadUInt32LittleEndian(login.AsSpan(offset + 1));
        }

        return false;
    }

    private static void AddToken(List<byte> tokens, byte type, List<byte> body)
    {
        tokens.Add(type);
        AddUInt16(tokens, body.Count);
        tokens.AddRange(body);
    }

    private static void AddUInt16(List<byte> bytes, int value)
    {
        bytes.Add((byte)value);
        bytes.Add((byte)(value >> 8));
    }

    private static async Task<byte[]?> ReadMessageAsync(Stream stream, CancellationToken cancellationToken)
    {
        var message = new List<byte>();
        var header = new byte[8];
        do
        {
            if (await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken) < header.Length)
            {
                return null;
            }

            var payload = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2)) - header.Length];
            await stream.ReadExactlyAsync(payload, cancellationToken);
            message.AddRange(payload);
        }
        while ((header[1] & 0x01) == 0);

        return [.. message];
    }

    private static byte[] Packet(byte type, ReadOnlySpan<byte> payload)
    {
        var packet = new byte[8 + payload.Length];
        packet[0] = type;
        packet[1] = 0x01; // End of message.
        BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2), (ushort)packet.Length);
        packet[6] = 1;
        payload.CopyTo(packet.AsSpan(8));
        return packet;
    }

    private static X509Certificate2 CreateCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=fake-sql-server", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var now = TimeProvider.System.GetUtcNow();
        using var created = request.CreateSelfSigned(now.AddMinutes(-5), now.AddHours(1));
        // Windows only uses a server key loaded from PKCS #12.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pkcs12), null);
    }

    /// <summary>Wraps and unwraps TLS records in PRELOGIN packets while the handshake lasts.</summary>
    private sealed class TdsHandshakeStream(NetworkStream network) : Stream
    {
        private byte[] pending = [];
        private int offset;

        public bool Handshaking { get; set; } = true;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (!Handshaking)
            {
                return await network.ReadAsync(buffer, cancellationToken);
            }

            while (offset == pending.Length)
            {
                var header = new byte[8];
                if (await network.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, cancellationToken) < header.Length)
                {
                    return 0;
                }

                pending = new byte[BinaryPrimitives.ReadUInt16BigEndian(header.AsSpan(2)) - header.Length];
                await network.ReadExactlyAsync(pending, cancellationToken);
                offset = 0;
            }

            var count = Math.Min(buffer.Length, pending.Length - offset);
            pending.AsMemory(offset, count).CopyTo(buffer);
            offset += count;
            return count;
        }

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
            Handshaking ? network.WriteAsync(Packet(PreLogin, buffer.Span), cancellationToken) : network.WriteAsync(buffer, cancellationToken);

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override Task FlushAsync(CancellationToken cancellationToken) => network.FlushAsync(cancellationToken);
        public override void Flush() => network.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}

/// <summary>Counts the TCP connections that reach a port and closes each one.</summary>
internal sealed class CountingTcpListener : IAsyncDisposable
{
    private readonly TcpListener listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource stopping = new();
    private readonly Task accepting;
    private int connections;

    public CountingTcpListener()
    {
        listener.Start();
        accepting = AcceptAsync();
    }

    public int Port => ((IPEndPoint)listener.LocalEndpoint).Port;
    public int Connections => Volatile.Read(ref connections);

    public async ValueTask DisposeAsync()
    {
        await stopping.CancelAsync();
        listener.Dispose();
        await accepting;
        stopping.Dispose();
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync(stopping.Token);
                Interlocked.Increment(ref connections);
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The test ended.
        }
    }
}
