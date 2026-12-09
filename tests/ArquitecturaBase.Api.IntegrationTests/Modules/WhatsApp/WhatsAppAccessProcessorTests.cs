using System.Collections.Concurrent;
using System.Globalization;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Delivery;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Phones;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// El procesador y la vuelta de la cola de acceso de WhatsApp (MW3): reintentan lo que Meta rechaza por un rato (131056, 130429, 5xx) con
/// espera, no insisten con lo que no va a cambiar ni con lo incierto, difieren sin gastar intentos si falta el turno de Redis, descartan
/// lo que vencería antes del próximo intento, devuelven a pendiente si el host se apaga antes del POST a Meta y reflejan un token inválido
/// o sin permisos en la salud de la app.
/// </summary>
public sealed class WhatsAppAccessProcessorTests
{
    private static readonly PhoneNumber Ana = PhoneNumber.Create("+5493515550101").Value;
    private static readonly PhoneNumber Beto = PhoneNumber.Create("+5493515550202").Value;

    private static readonly TimeSpan DefaultRetryDelay = TimeSpan.FromSeconds(new WhatsAppOptions().RetryDelaySeconds);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Pair_rate_limit_is_retried_after_six_seconds_and_not_before()
    {
        var clock = new TimerCountingTimeProvider();
        var client = new ScriptedCloudClient().Script(Ana, Failed(WhatsAppSendFailure.PairRateLimited, 131056), Sent());
        await using var harness = CreateHarness(client, clock);
        harness.Enqueue(Text(Ana));

        var firstRound = harness.Round.ProcessNextAsync(Ct);
        await WaitUntilAsync(() => clock.TimersCreated == 1);

        clock.Advance(TimeSpan.FromSeconds(6) - TimeSpan.FromMilliseconds(1));
        await Task.Delay(50, Ct);
        Assert.False(firstRound.IsCompleted);
        Assert.Equal(1, client.AttemptsFor(Ana));

        clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(TimeSpan.Zero, await firstRound);
        Assert.Null(await harness.Round.ProcessNextAsync(Ct));
        Assert.Equal(2, client.AttemptsFor(Ana));
        Assert.Single(client.Delivered);
    }

    [Fact]
    public async Task A_message_waiting_for_its_turn_is_given_back_when_the_host_stops_before_meta()
    {
        var clock = new FakeTimeProvider();
        var client = new ScriptedCloudClient().Script(Ana, Sent());
        var recorder = new RecordingDeliveryService();
        var acquiring = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocking = new BlockingCoordinator(acquiring);
        await using var harness = CreateHarness(client, clock, recorder: recorder, coordinator: blocking);
        harness.Enqueue(Text(Ana));

        var round = harness.Round.ProcessNextAsync(Ct);
        await acquiring.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        harness.Lifetime.StopApplication();

        Assert.Null(await round);
        Assert.Equal(0, client.AttemptsFor(Ana));
        Assert.Empty(recorder.Unsent);
        Assert.True(harness.Source.HasUnclaimedPending(Ana));
    }

    [Fact]
    public async Task A_held_recipient_is_deferred_and_the_next_ready_recipient_is_sent_immediately()
    {
        var clock = new FakeTimeProvider();
        var client = new ScriptedCloudClient().Script(Ana, Sent()).Script(Beto, Sent());
        await using var harness = CreateHarness(client, clock, coordinator: new HeldRecipientCoordinator(Ana));
        harness.Enqueue(Text(Ana));
        harness.Enqueue(Text(Beto));
        using var attempts = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        try
        {
            Assert.True(await harness.Processor.RunNextAsync(attempts.Token).WaitAsync(TimeSpan.FromSeconds(1), Ct));
            Assert.True(await harness.Processor.RunNextAsync(attempts.Token).WaitAsync(TimeSpan.FromSeconds(1), Ct));
        }
        finally
        {
            await attempts.CancelAsync();
        }

        Assert.Equal(0, client.AttemptsFor(Ana));
        Assert.Equal(1, client.AttemptsFor(Beto));
        Assert.Equal(Beto, Assert.Single(client.Delivered).To);
    }

    [Fact]
    public async Task An_uncertain_send_is_not_retried_nor_reported_as_unsent()
    {
        var clock = new TimerCountingTimeProvider();
        var client = new ScriptedCloudClient().Script(Ana, WhatsAppSendResult.Uncertain(), Sent());
        var recorder = new RecordingDeliveryService();
        await using var harness = CreateHarness(client, clock, recorder: recorder);
        harness.Enqueue(Text(Ana));

        Assert.Null(await harness.Round.ProcessNextAsync(Ct));

        Assert.Equal(1, client.AttemptsFor(Ana));
        Assert.Equal(0, clock.TimersCreated);
        Assert.Empty(recorder.Unsent);
        Assert.Equal(Ana, Assert.Single(recorder.Uncertain).To);
    }

    [Fact]
    public async Task A_message_whose_turn_cannot_be_taken_waits_and_goes_out_once_redis_is_back()
    {
        var clock = new TimerCountingTimeProvider();
        var client = new ScriptedCloudClient().Script(Ana, Sent());
        var recorder = new RecordingDeliveryService();
        // Three Redis outages, as many as MaxAttempts: none spends a send attempt.
        var coordinator = new FailingDispatchCoordinator(failures: 3);
        await using var harness = CreateHarness(client, clock, recorder: recorder, coordinator: coordinator);
        harness.Enqueue(Text(Ana));

        for (var outage = 1; outage <= 3; outage++)
        {
            var round = harness.Round.ProcessNextAsync(Ct);
            await WaitUntilAsync(() => clock.TimersCreated == outage);
            Assert.Equal(0, client.AttemptsFor(Ana));
            clock.Advance(DefaultRetryDelay);
            Assert.Equal(TimeSpan.Zero, await round);
        }

        Assert.Null(await harness.Round.ProcessNextAsync(Ct));
        Assert.Equal((4, 1), (coordinator.Attempts, client.AttemptsFor(Ana)));
        Assert.Empty(recorder.Unsent);
        Assert.Single(recorder.Sent);
    }

    [Fact]
    public async Task A_message_that_expires_while_it_waits_for_its_turn_is_not_sent()
    {
        var clock = new TimerCountingTimeProvider();
        var client = new ScriptedCloudClient().Script(Ana, Sent());
        var recorder = new RecordingDeliveryService();
        await using var harness = CreateHarness(
            client,
            clock,
            recorder: recorder,
            coordinator: new FailingDispatchCoordinator(failures: int.MaxValue));
        harness.Enqueue(Text(Ana) with { ExpiresAtUtc = clock.GetUtcNow().UtcDateTime.AddSeconds(10) });

        var first = harness.Round.ProcessNextAsync(Ct);
        await WaitUntilAsync(() => clock.TimersCreated == 1);
        clock.Advance(DefaultRetryDelay);
        Assert.Equal(TimeSpan.Zero, await first);

        // At +6s, another 6s wait (+12s) falls after ExpiresAtUtc (+10s): dropped immediately without waiting again.
        Assert.Null(await harness.Round.ProcessNextAsync(Ct));
        Assert.Equal(0, client.AttemptsFor(Ana));
        Assert.Equal(Ana, Assert.Single(recorder.Unsent).To);
    }

    [Fact]
    public async Task A_login_code_whose_retry_would_fall_after_its_expiry_is_dropped_and_reported_as_unsent()
    {
        var clock = new FakeTimeProvider();
        var client = new ScriptedCloudClient().Script(Ana, Failed(WhatsAppSendFailure.Transient, 131000), Sent());
        var recorder = new RecordingDeliveryService();
        await using var harness = CreateHarness(client, clock, recorder: recorder, retryDelaySeconds: 10);
        harness.Enqueue(new WhatsAppLoginCodeMessage(Ana, "es", "123456")
        {
            ExpiresAtUtc = clock.GetUtcNow().UtcDateTime.AddSeconds(5),
        });

        Assert.Null(await harness.Round.ProcessNextAsync(Ct));

        Assert.Equal(1, client.AttemptsFor(Ana));
        Assert.Empty(client.Delivered);
        Assert.Equal(Ana, Assert.Single(recorder.Unsent).To);
    }

    [Fact]
    public async Task Transient_failures_longer_than_short_wait_return_the_configured_delay_for_wolverine()
    {
        var clock = new FakeTimeProvider();
        var client = new ScriptedCloudClient().Script(Ana, Failed(WhatsAppSendFailure.Transient), Sent());
        await using var harness = CreateHarness(client, clock, retryDelaySeconds: 10);
        harness.Enqueue(Text(Ana));

        var delay = await harness.Round.ProcessNextAsync(Ct);
        Assert.Equal(TimeSpan.FromSeconds(10), delay);
        Assert.Equal(1, client.AttemptsFor(Ana));

        clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Null(await harness.Round.ProcessNextAsync(Ct));
        Assert.Equal(2, client.AttemptsFor(Ana));
        Assert.Single(client.Delivered);
    }

    [Fact]
    public async Task After_three_attempts_the_message_is_dropped_and_the_other_one_is_sent()
    {
        var clock = new FakeTimeProvider();
        var client = new ScriptedCloudClient().Script(
            Ana,
            Failed(WhatsAppSendFailure.RateLimited, 130429),
            Failed(WhatsAppSendFailure.Transient),
            Failed(WhatsAppSendFailure.Transient),
            Sent());
        await using var harness = CreateHarness(client, clock);
        harness.Enqueue(Text(Ana));
        harness.Enqueue(Text(Beto));

        await DrainAllAsync(harness, clock);

        Assert.Equal(WhatsAppAccessProcessor.MaxAttempts, client.AttemptsFor(Ana));
        Assert.Equal(Beto, Assert.Single(client.Delivered).To);
    }

    [Theory]
    [InlineData("OutsideCustomerServiceWindow")]
    [InlineData("Undeliverable")]
    [InlineData("RecipientNotAllowed")]
    [InlineData("InvalidToken")]
    [InlineData("MissingPermission")]
    [InlineData("Other")]
    public async Task Failures_that_would_fail_again_are_not_retried(string failure)
    {
        var clock = new TimerCountingTimeProvider();
        var client = new ScriptedCloudClient().Script(Ana, Failed(Enum.Parse<WhatsAppSendFailure>(failure)), Sent());
        await using var harness = CreateHarness(client, clock);
        harness.Enqueue(Text(Ana));
        harness.Enqueue(Text(Beto));

        await DrainAllAsync(harness, clock);

        Assert.Equal(0, clock.TimersCreated);
        Assert.Equal(1, client.AttemptsFor(Ana));
        Assert.Equal(Beto, Assert.Single(client.Delivered).To);
    }

    [Theory]
    [InlineData("InvalidToken", 190, "rejected the access token")]
    [InlineData("MissingPermission", 10, "lacks a permission")]
    public async Task A_token_problem_is_logged_as_an_error_and_degrades_health_until_a_message_is_sent(
        string failure,
        int metaCode,
        string whichProblem)
    {
        var client = new ScriptedCloudClient().Script(Ana, Failed(Enum.Parse<WhatsAppSendFailure>(failure), metaCode));
        var logger = new FakeLogger<WhatsAppAccessProcessor>();
        var health = new WhatsAppHealth();
        var check = new WhatsAppHealthCheck(new WhatsAppAvailability(IsEnabled: true), health);
        await using var harness = CreateHarness(client, new FakeTimeProvider(), logger: logger, health: health);

        harness.Enqueue(Text(Ana));
        Assert.Null(await harness.Round.ProcessNextAsync(Ct));

        var degraded = await check.CheckHealthAsync(new HealthCheckContext(), Ct);
        Assert.Equal(HealthStatus.Degraded, degraded.Status);
        Assert.Contains(whichProblem, degraded.Description, StringComparison.Ordinal);
        Assert.Contains("restart the Api", degraded.Description, StringComparison.Ordinal);

        harness.Enqueue(Text(Beto));
        Assert.Null(await harness.Round.ProcessNextAsync(Ct));
        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext(), Ct)).Status);

        var error = Assert.Single(logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Error);
        Assert.Contains(whichProblem, error.Message, StringComparison.Ordinal);
        Assert.Contains("restart the Api", error.Message, StringComparison.Ordinal);
        Assert.Contains(
            string.Create(CultureInfo.InvariantCulture, $"(Meta code {metaCode})"),
            error.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task Logs_show_the_masked_number_and_never_the_full_one()
    {
        var client = new ScriptedCloudClient().Script(Ana, Failed(WhatsAppSendFailure.OutsideCustomerServiceWindow, 131047));
        var logger = new FakeLogger<WhatsAppAccessProcessor>();
        var clock = new FakeTimeProvider();
        await using var harness = CreateHarness(client, clock, logger: logger);
        harness.Enqueue(Text(Ana));
        harness.Enqueue(Text(Beto));

        await DrainAllAsync(harness, clock);

        var messages = logger.Collector.GetSnapshot().Select(record => record.Message).ToList();
        Assert.Contains(messages, message => message.Contains("+54 9 351 •••• 0101", StringComparison.Ordinal));
        Assert.DoesNotContain(messages, message => message.Contains(Ana.Value, StringComparison.Ordinal));
        Assert.DoesNotContain(messages, message => message.Contains(Beto.Value, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_sent_message_is_recorded_with_the_id_meta_returned_and_one_not_sent_is_not()
    {
        var client = new ScriptedCloudClient().Script(Ana, Failed(WhatsAppSendFailure.Undeliverable, 131026));
        var recorder = new RecordingDeliveryService();
        var clock = new FakeTimeProvider();
        await using var harness = CreateHarness(client, clock, recorder: recorder);
        harness.Enqueue(Text(Ana));
        harness.Enqueue(Text(Beto));

        await DrainAllAsync(harness, clock);

        var recorded = Assert.Single(recorder.Sent);
        Assert.Equal("wamid.test", recorded.WaMessageId);
        Assert.Equal(Beto, recorded.Message.To);
    }

    [Fact]
    public async Task A_message_that_was_not_sent_is_reported_once_whatever_the_reason()
    {
        var (carla, dario, elena) = (
            PhoneNumber.Create("+5493515550303").Value,
            PhoneNumber.Create("+5493515550404").Value,
            PhoneNumber.Create("+5493515550505").Value);
        var clock = new FakeTimeProvider();
        var client = new ScriptedCloudClient()
            .Script(Ana, Failed(WhatsAppSendFailure.Other, 132001))
            .Script(Beto, Failed(WhatsAppSendFailure.InvalidToken, 190))
            .Throws(carla)
            .Script(
                dario,
                Failed(WhatsAppSendFailure.Transient),
                Failed(WhatsAppSendFailure.Transient),
                Failed(WhatsAppSendFailure.Transient));
        var recorder = new RecordingDeliveryService();
        await using var harness = CreateHarness(client, clock, recorder: recorder);
        harness.Enqueue(Text(Ana));
        harness.Enqueue(Text(Beto));
        harness.Enqueue(Text(carla));
        harness.Enqueue(Text(dario));
        harness.Enqueue(Text(elena));

        await DrainAllAsync(harness, clock);

        Assert.Equal(1, client.AttemptsFor(carla));
        Assert.Equal([Ana, Beto, carla, dario], recorder.Unsent.Select(message => message.To));
        Assert.Equal(elena, Assert.Single(client.Delivered).To);
    }

    [Fact]
    public async Task A_failure_to_report_a_message_that_was_not_sent_is_logged_and_the_queue_goes_on()
    {
        var client = new ScriptedCloudClient().Script(Ana, Failed(WhatsAppSendFailure.Other, 132001));
        var recorder = new RecordingDeliveryService { FailsUnsent = message => message.To == Ana };
        var logger = new FakeLogger<WhatsAppAccessProcessor>();
        var clock = new FakeTimeProvider();
        await using var harness = CreateHarness(client, clock, logger: logger, recorder: recorder);
        harness.Enqueue(Text(Ana));
        harness.Enqueue(Text(Beto));

        await DrainAllAsync(harness, clock);

        Assert.Equal(1, client.AttemptsFor(Ana));
        Assert.Equal(Beto, Assert.Single(client.Delivered).To);
        Assert.Empty(recorder.Unsent);

        var warning = Assert.Single(
            logger.Collector.GetSnapshot(),
            record => record.Message.Contains("could not be saved", StringComparison.Ordinal));
        Assert.Equal(LogLevel.Warning, warning.Level);
        Assert.Contains("was not sent", warning.Message, StringComparison.Ordinal);
        Assert.Contains("+54 9 351 •••• 0101", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Ana.Value, warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failure_to_record_does_not_send_the_message_again()
    {
        var clock = new TimerCountingTimeProvider();
        var client = new ScriptedCloudClient();
        var recorder = new RecordingDeliveryService { FailsSent = message => message.To == Ana };
        var logger = new FakeLogger<WhatsAppAccessProcessor>();
        await using var harness = CreateHarness(client, clock, logger: logger, recorder: recorder);
        harness.Enqueue(Text(Ana));
        harness.Enqueue(Text(Beto));

        await DrainAllAsync(harness, clock);

        Assert.Equal(1, client.AttemptsFor(Ana));
        Assert.Equal(0, clock.TimersCreated);
        Assert.Equal(Beto, Assert.Single(recorder.Sent).Message.To);

        var warning = Assert.Single(logger.Collector.GetSnapshot(), record => record.Level == LogLevel.Warning);
        Assert.Contains("could not be saved", warning.Message, StringComparison.Ordinal);
        Assert.Contains("+54 9 351 •••• 0101", warning.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(Ana.Value, warning.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Health_is_healthy_and_says_disabled_when_whatsapp_is_off()
    {
        var check = new WhatsAppHealthCheck(new WhatsAppAvailability(IsEnabled: false), new WhatsAppHealth());

        var result = await check.CheckHealthAsync(new HealthCheckContext(), Ct);

        Assert.Equal(HealthStatus.Healthy, result.Status);
        Assert.Equal("disabled", result.Description);
    }

    private static async Task DrainAllAsync(Harness harness, FakeTimeProvider clock)
    {
        for (var guard = 0; guard < 20; guard++)
        {
            var nextTask = harness.Round.ProcessNextAsync(Ct);
            while (!nextTask.IsCompleted)
            {
                await Task.Delay(10, Ct);
                if (!nextTask.IsCompleted)
                {
                    clock.Advance(DefaultRetryDelay);
                }
            }

            var delay = await nextTask;
            if (delay is null)
            {
                return;
            }

            if (delay.Value > TimeSpan.Zero)
            {
                clock.Advance(delay.Value);
            }
        }

        Assert.Fail("The access queue did not drain within 20 rounds.");
    }

    private static Harness CreateHarness(
        ScriptedCloudClient client,
        TimeProvider clock,
        ILogger<WhatsAppAccessProcessor>? logger = null,
        WhatsAppHealth? health = null,
        int? retryDelaySeconds = null,
        RecordingDeliveryService? recorder = null,
        IWhatsAppDispatchCoordinator? coordinator = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IWhatsAppCloudClient>(client);
        services.AddSingleton<IWhatsAppDeliveryService>(recorder ?? new RecordingDeliveryService());
        var provider = services.BuildServiceProvider();

        var options = Options.Create(new WhatsAppOptions
        {
            PhoneNumberId = "1234567890",
            AccessToken = "test-access-token",
            RetryDelaySeconds = retryDelaySeconds ?? new WhatsAppOptions().RetryDelaySeconds,
        });
        var source = new InMemorySource(clock);
        var lifetime = new ControllableLifetime();
        var processor = new WhatsAppAccessProcessor(
            source,
            provider.GetRequiredService<IServiceScopeFactory>(),
            options,
            new LibPhoneNumberParser(),
            health ?? new WhatsAppHealth(),
            clock,
            coordinator ?? new ImmediateCoordinator(),
            lifetime,
            logger ?? NullLogger<WhatsAppAccessProcessor>.Instance);
        var round = new WhatsAppAccessRoundService(processor, source, clock);
        return new Harness(provider, source, lifetime, processor, round);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        while (!condition())
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private static WhatsAppTextMessage Text(PhoneNumber to) => new(to, "Hola");

    private static WhatsAppSendResult Sent() => WhatsAppSendResult.Sent("wamid.test");

    private static WhatsAppSendResult Failed(WhatsAppSendFailure failure, int? metaErrorCode = null) =>
        WhatsAppSendResult.Failed(failure, metaErrorCode);

    private sealed class Harness(
        ServiceProvider provider,
        InMemorySource source,
        ControllableLifetime lifetime,
        IWhatsAppAccessProcessor processor,
        IWhatsAppAccessRoundService round)
        : IAsyncDisposable
    {
        public InMemorySource Source => source;
        public ControllableLifetime Lifetime => lifetime;
        public IWhatsAppAccessProcessor Processor => processor;
        public IWhatsAppAccessRoundService Round => round;

        public void Enqueue(WhatsAppOutboundMessage message) => source.Enqueue(message);

        public async ValueTask DisposeAsync()
        {
            lifetime.Dispose();
            await provider.DisposeAsync();
        }
    }

    private sealed class ControllableLifetime : IHostApplicationLifetime, IDisposable
    {
        private readonly CancellationTokenSource _stopping = new();

        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => _stopping.Token;
        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication() => _stopping.Cancel();
        public void Dispose() => _stopping.Dispose();
    }

    private sealed class ImmediateCoordinator : IWhatsAppDispatchCoordinator
    {
        public Task<IWhatsAppDispatchLease> AcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken) =>
            Task.FromResult<IWhatsAppDispatchLease>(new ImmediateLease());

        public async Task<IWhatsAppDispatchLease?> TryAcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken) =>
            await AcquireAsync(recipient, cancellationToken);

        private sealed class ImmediateLease : IWhatsAppDispatchLease
        {
            public CancellationToken LostOwnership => CancellationToken.None;
            public void MarkProviderInvoked() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class BlockingCoordinator(TaskCompletionSource acquiring) : IWhatsAppDispatchCoordinator
    {
        public async Task<IWhatsAppDispatchLease> AcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken)
        {
            acquiring.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("Unreachable.");
        }

        public async Task<IWhatsAppDispatchLease?> TryAcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken) =>
            await AcquireAsync(recipient, cancellationToken);
    }

    private sealed class HeldRecipientCoordinator(PhoneNumber heldRecipient) : IWhatsAppDispatchCoordinator
    {
        private readonly ImmediateCoordinator available = new();

        public async Task<IWhatsAppDispatchLease> AcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken)
        {
            if (recipient != heldRecipient) return await available.AcquireAsync(recipient, cancellationToken);

            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new InvalidOperationException("The held turn did not become available.");
        }

        public async Task<IWhatsAppDispatchLease?> TryAcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken) =>
            recipient == heldRecipient ? null : await available.AcquireAsync(recipient, cancellationToken);
    }

    private sealed class InMemorySource(TimeProvider clock)
        : IDurableDeliverySource<WhatsAppOutboundMessage>, IDeliveryReader
    {
        private readonly List<Entry> _entries = [];
        private int _order;

        public void Enqueue(WhatsAppOutboundMessage message)
        {
            var now = clock.GetUtcNow().UtcDateTime;
            var expires = message.ExpiresAtUtc ?? now.AddDays(1);
            _entries.Add(new Entry(Guid.CreateVersion7(), _order++, message, expires));
        }

        public bool HasUnclaimedPending(PhoneNumber to) =>
            _entries.Any(entry => !entry.Claimed && entry.AvailableAtUtc is null && entry.Message.To == to);

        public Task<ClaimedDelivery<WhatsAppOutboundMessage>?> ClaimNextAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var now = clock.GetUtcNow().UtcDateTime;
            _entries.RemoveAll(entry => entry.ExpiresAtUtc <= now);
            var ready = _entries
                .Where(entry => !entry.Claimed && (entry.AvailableAtUtc is null || entry.AvailableAtUtc <= now))
                .OrderBy(entry => entry.Order)
                .FirstOrDefault();
            if (ready is null) return Task.FromResult<ClaimedDelivery<WhatsAppOutboundMessage>?>(null);
            ready.Claimed = true;
            return Task.FromResult<ClaimedDelivery<WhatsAppOutboundMessage>?>(
                new ClaimedDelivery<WhatsAppOutboundMessage>(ready.Id, ready.Message, ready.SendFailures));
        }

        public Task CompleteAsync(Guid id, CancellationToken cancellationToken)
        {
            _entries.RemoveAll(entry => entry.Id == id);
            return Task.CompletedTask;
        }

        public Task ReleaseAsync(Guid id, CancellationToken cancellationToken)
        {
            if (_entries.FirstOrDefault(entry => entry.Id == id) is { } entry)
            {
                entry.Claimed = false;
                entry.AvailableAtUtc = null;
            }

            return Task.CompletedTask;
        }

        public Task<DeliveryRetry> RetryLaterAsync(Guid id, TimeSpan firstWait, TimeSpan longestWait, CancellationToken cancellationToken) =>
            RetryAfterAsync(id, firstWait, cancellationToken);

        public Task<DeliveryRetry> RetryAfterAsync(Guid id, TimeSpan wait, CancellationToken cancellationToken)
        {
            if (_entries.FirstOrDefault(entry => entry.Id == id) is not { } entry) return Task.FromResult(DeliveryRetry.NotReturned);
            var available = clock.GetUtcNow().UtcDateTime + wait;
            if (available >= entry.ExpiresAtUtc)
            {
                _entries.Remove(entry);
                return Task.FromResult(DeliveryRetry.Expired);
            }

            entry.Claimed = false;
            entry.AvailableAtUtc = available;
            entry.SendFailures++;
            return Task.FromResult(DeliveryRetry.Waits);
        }

        public Task<DeliveryRetry> DeferAsync(Guid id, TimeSpan wait, CancellationToken cancellationToken)
        {
            if (_entries.FirstOrDefault(entry => entry.Id == id) is not { } entry) return Task.FromResult(DeliveryRetry.NotReturned);
            var now = clock.GetUtcNow().UtcDateTime;
            var available = now + wait;
            if (now >= entry.ExpiresAtUtc || available >= entry.ExpiresAtUtc)
            {
                _entries.Remove(entry);
                return Task.FromResult(DeliveryRetry.Expired);
            }

            entry.Claimed = false;
            entry.AvailableAtUtc = available;
            return Task.FromResult(DeliveryRetry.Waits);
        }

        public Task<DateTime?> FindNextAvailableAtAsync(
            string channel,
            IReadOnlyCollection<string> messageTypes,
            DateTime nowUtc,
            CancellationToken cancellationToken)
        {
            var unclaimed = _entries
                .Where(entry => !entry.Claimed && entry.ExpiresAtUtc > nowUtc)
                .Select(entry => entry.AvailableAtUtc is { } due && due > nowUtc ? due : nowUtc)
                .ToList();
            return Task.FromResult<DateTime?>(unclaimed.Count == 0 ? null : unclaimed.Min());
        }

        private sealed class Entry(Guid id, int order, WhatsAppOutboundMessage message, DateTime expiresAtUtc)
        {
            public Guid Id { get; } = id;
            public int Order { get; } = order;
            public WhatsAppOutboundMessage Message { get; } = message;
            public DateTime ExpiresAtUtc { get; } = expiresAtUtc;
            public bool Claimed { get; set; }
            public DateTime? AvailableAtUtc { get; set; }
            public int SendFailures { get; set; }
        }
    }

    private sealed class TimerCountingTimeProvider : FakeTimeProvider
    {
        private int _timersCreated;

        public int TimersCreated => Volatile.Read(ref _timersCreated);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            Interlocked.Increment(ref _timersCreated);
            return timer;
        }
    }

    private sealed class RecordingDeliveryService : IWhatsAppDeliveryService
    {
        public ConcurrentQueue<SentMessage> Sent { get; } = new();
        public ConcurrentQueue<WhatsAppOutboundMessage> Unsent { get; } = new();
        public ConcurrentQueue<WhatsAppOutboundMessage> Uncertain { get; } = new();

        public Func<WhatsAppOutboundMessage, bool> FailsSent { get; init; } = _ => false;
        public Func<WhatsAppOutboundMessage, bool> FailsUnsent { get; init; } = _ => false;

        public Task<Result> RecordUncertainAsync(WhatsAppOutboundMessage message, CancellationToken cancellationToken)
        {
            Uncertain.Enqueue(message);
            return Task.FromResult(Result.Success());
        }

        public Task<Result> RecordSentAsync(
            WhatsAppOutboundMessage message,
            string waMessageId,
            CancellationToken cancellationToken)
        {
            if (FailsSent(message))
            {
                throw new InvalidOperationException("The database is down.");
            }

            Sent.Enqueue(new SentMessage(message, waMessageId));
            return Task.FromResult(Result.Success());
        }

        public Task<Result> RecordUnsentAsync(WhatsAppOutboundMessage message, CancellationToken cancellationToken)
        {
            if (FailsUnsent(message))
            {
                throw new InvalidOperationException("The database is down.");
            }

            Unsent.Enqueue(message);
            return Task.FromResult(Result.Success());
        }
    }

    private sealed record SentMessage(WhatsAppOutboundMessage Message, string WaMessageId);

    private sealed class ScriptedCloudClient : IWhatsAppCloudClient
    {
        private readonly ConcurrentDictionary<PhoneNumber, ConcurrentQueue<WhatsAppSendResult>> _scripts = new();
        private readonly ConcurrentDictionary<PhoneNumber, int> _attempts = new();
        private readonly ConcurrentDictionary<PhoneNumber, bool> _throwing = new();

        public ConcurrentQueue<WhatsAppOutboundMessage> Delivered { get; } = new();

        public ScriptedCloudClient Script(PhoneNumber to, params WhatsAppSendResult[] results)
        {
            _scripts[to] = new ConcurrentQueue<WhatsAppSendResult>(results);
            return this;
        }

        public ScriptedCloudClient Throws(PhoneNumber to)
        {
            _throwing[to] = true;
            return this;
        }

        public int AttemptsFor(PhoneNumber to) => _attempts.GetValueOrDefault(to);

        public Task<WhatsAppSendResult> SendAsync(WhatsAppOutboundMessage message, CancellationToken cancellationToken)
        {
            _attempts.AddOrUpdate(message.To, 1, (_, previous) => previous + 1);

            if (_throwing.ContainsKey(message.To))
            {
                throw new InvalidOperationException("The client has a bug.");
            }

            var result = _scripts.TryGetValue(message.To, out var script) && script.TryDequeue(out var next) ? next : Sent();
            if (result.IsSent)
            {
                Delivered.Enqueue(message);
            }

            return Task.FromResult(result);
        }
    }
}
