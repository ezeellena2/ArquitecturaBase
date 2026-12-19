using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

public sealed class HostStartupTests
{
    [Fact]
    public async Task An_already_started_host_does_not_leave_the_worker_waiting()
    {
        var lifetime = new Lifetime(new CancellationToken(canceled: true));
        Assert.True(await lifetime.WaitForStartupAsync(TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_first_signal_decides_whether_the_worker_can_recover_pending_work(bool startFirst)
    {
        using var started = new CancellationTokenSource();
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var wait = new Lifetime(started.Token).WaitForStartupAsync(stopping.Token);
        Assert.False(wait.IsCompleted);

        (startFirst ? started : stopping).Cancel();
        (startFirst ? stopping : started).Cancel();
        Assert.Equal(startFirst, await wait);
    }

    private sealed class Lifetime(CancellationToken started) : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => started;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() => throw new NotSupportedException();
    }
}
