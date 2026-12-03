using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Assistant;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Channels;

public sealed class UnavailableSupportRequestChannelTests
{
    [Fact]
    public async Task Without_an_installed_owner_the_channel_reports_not_installed_and_rejects_creation()
    {
        using var provider = new ServiceCollection().AddApplication().BuildServiceProvider();
        using var scope = provider.CreateScope();
        var channel = Assert.IsType<UnavailableSupportRequestChannel>(scope.ServiceProvider.GetRequiredService<ISupportRequestChannel>());
        var ct = TestContext.Current.CancellationToken;

        var access = await channel.FindAccessAsync(Guid.NewGuid(), ct);
        Assert.Equal(SupportRequestChannelAvailability.NotInstalled, access.Availability);
        Assert.False(access.IsInstalled);
        Assert.False(access.IsEnabled);
        Assert.False(access.CanRequest);
        Assert.Null(access.ProposeCapability);
        Assert.Equal(SupportRequestLimits.None, access.Limits);

        var created = await channel.CreateAsync(
            new SupportRequestCreationRequest(
                Guid.NewGuid(),
                SupportRequestKind.Problem,
                "El listado no responde",
                "Al filtrar por fecha queda cargando.",
                "phone",
                [],
                Guid.NewGuid()),
            ct);
        Assert.True(created.IsFailure);
        Assert.Equal(SupportRequestChannelErrors.NotInstalled, created.Error);
    }

    [Fact]
    public async Task Cancellation_remains_observable_without_an_installed_owner()
    {
        var channel = new UnavailableSupportRequestChannel();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => channel.FindAccessAsync(Guid.NewGuid(), cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => channel.CreateAsync(null!, cancelled.Token));
    }

    [Fact]
    public void Neutral_errors_preserve_rate_limit_wait_and_already_created_ticket_metadata()
    {
        var rateLimited = SupportRequestChannelErrors.RateLimited(10, 125);
        Assert.True(SupportRequestChannelErrors.TryGetRateLimit(rateLimited, out var limitPerHour, out var retryAfterSeconds));
        Assert.Equal((10, 125), (limitPerHour, retryAfterSeconds));
        Assert.False(SupportRequestChannelErrors.TryGetRateLimit(SupportRequestChannelErrors.Forbidden, out _, out _));

        var existingId = Guid.NewGuid();
        var alreadyCreated = SupportRequestChannelErrors.AlreadyCreated(existingId, "SOP-132");
        Assert.True(SupportRequestChannelErrors.TryGetAlreadyCreated(alreadyCreated, out var requestId, out var ticketKey));
        Assert.Equal((existingId, "SOP-132"), (requestId, ticketKey));

        var pendingTicket = SupportRequestChannelErrors.AlreadyCreated(existingId, null);
        Assert.True(SupportRequestChannelErrors.TryGetAlreadyCreated(pendingTicket, out var pendingId, out var nullKey));
        Assert.Equal((existingId, (string?)null), (pendingId, nullKey));
        Assert.False(SupportRequestChannelErrors.TryGetAlreadyCreated(SupportRequestChannelErrors.Invalid, out _, out _));
    }
}
