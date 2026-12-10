using System.Net;
using System.Net.Http.Headers;
using System.Text;
using ArquitecturaBase.Infrastructure.Modules.Mcp.Transport;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Mcp;

public sealed class McpTransportPolicyTests
{
    [Theory]
    [InlineData("0.1.2.3")]
    [InlineData("10.0.0.1")]
    [InlineData("100.64.0.1")]
    [InlineData("127.0.0.1")]
    [InlineData("169.254.169.254")]
    [InlineData("172.31.0.1")]
    [InlineData("192.168.0.1")]
    [InlineData("198.18.0.1")]
    [InlineData("224.0.0.1")]
    [InlineData("::1")]
    [InlineData("::ffff:8.8.8.8")]
    [InlineData("fc00::1")]
    [InlineData("fe80::1")]
    [InlineData("2002:7f00:1::1")]
    public void Internal_reserved_and_mapped_addresses_are_rejected(string address) =>
        Assert.False(McpAddressPolicy.IsPublic(IPAddress.Parse(address)));

    [Theory]
    [InlineData("9.9.9.9")]
    [InlineData("2606:4700:4700::1111")]
    public void Public_addresses_pass_the_address_gate(string address) =>
        Assert.True(McpAddressPolicy.IsPublic(IPAddress.Parse(address)));

    [Fact]
    public void The_transport_validates_at_connect_and_disables_proxies_redirects_and_cookies()
    {
        using var handler = McpAddressPolicy.CreateHandler();
        Assert.NotNull(handler.ConnectCallback);
        Assert.False(handler.UseProxy);
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseCookies);
        Assert.Equal(0, handler.MaxResponseDrainSize);
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("text/event-stream")]
    public async Task The_response_limit_applies_even_without_a_content_length(string mediaType)
    {
        var bytes = Encoding.UTF8.GetBytes(new string('x', McpResponseReader.MaximumBytes + 1));
        using var stream = new NonSeekableMemoryStream(bytes);
        using var responseBody = new StreamContent(stream);
        responseBody.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        Assert.Null(responseBody.Headers.ContentLength);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            McpResponseReader.ReadAsync(responseBody, requestId: 1, TestContext.Current.CancellationToken));
        Assert.Equal(McpResponseReader.MaximumBytes, stream.BytesRead);
    }

    private sealed class NonSeekableMemoryStream(byte[] contents) : MemoryStream(contents)
    {
        public override bool CanSeek => false;
        public int BytesRead { get; private set; }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var count = await base.ReadAsync(buffer, cancellationToken);
            BytesRead += count;
            return count;
        }
    }
}
