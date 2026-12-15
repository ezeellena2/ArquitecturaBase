using System.Net;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Delivery;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Phones;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// Nunca se registra el token, el código, la URL del enlace ni el número completo (sección 9 del spec y reglas del plan). Corre la
/// registración real, con resiliencia en todos los clientes y todos los niveles de log, para que también cuenten los logs del HttpClient y
/// de la resiliencia.
/// </summary>
public sealed class WhatsAppLogPrivacyTests
{
    private const string AccessToken = "test-access-token";
    private const string Code = "482913";
    private const string LinkToken = "test-link-token";
    private const string LinkUrl = "https://localhost:5173/ingresar#t=" + LinkToken;

    private static readonly PhoneNumber To = PhoneNumber.Create("+5493515550303").Value;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task No_log_carries_the_token_the_code_the_link_or_the_full_number()
    {
        // En el orden de la cola: el código choca con el token, el enlace con la ventana de 24 horas, los botones fallan tres veces, el
        // segundo código choca con un permiso que falta y el texto sale.
        var handler = new FakeMetaHandler(call => call switch
        {
            1 => FakeMetaHandler.Error(HttpStatusCode.Unauthorized, 190),
            2 => FakeMetaHandler.Error(HttpStatusCode.BadRequest, 131047),
            3 or 4 or 5 => FakeMetaHandler.Error(HttpStatusCode.InternalServerError, 131000),
            6 => FakeMetaHandler.Error(HttpStatusCode.Forbidden, 10),
            _ => FakeMetaHandler.Success(),
        });
        var clock = new FakeTimeProvider();
        var source = new InMemorySource(
            clock,
            new WhatsAppLoginCodeMessage(To, "es", Code),
            new WhatsAppLinkButtonMessage(To, "Tocá Entrar para ingresar.", "Entrar", LinkUrl),
            new WhatsAppReplyButtonsMessage(To, "¿Creamos tu cuenta?", [new WhatsAppReplyButton("signup:yes", "Sí")]),
            new WhatsAppLoginCodeMessage(To, "en", Code),
            new WhatsAppTextMessage(To, "Listo."));

        await using var provider = BuildProvider(handler, clock, source);
        var collector = provider.GetFakeLogCollector();
        var hostedServices = provider.GetServices<IHostedService>().ToList();

        foreach (var service in hostedServices)
        {
            await service.StartAsync(Ct);
        }

        try
        {
            var processor = provider.GetRequiredService<IWhatsAppAccessProcessor>();
            while (source.HasPending)
            {
                Assert.True(await processor.RunNextAsync(Ct));
                if (source.NextReadyWait is { } wait && wait > TimeSpan.Zero)
                {
                    clock.Advance(wait);
                }
            }

            Assert.Equal(7, handler.Calls);
            Assert.Contains(collector.GetSnapshot(), record => record.Message.Contains("was sent", StringComparison.Ordinal));
        }
        finally
        {
            foreach (var service in hostedServices)
            {
                await service.StopAsync(Ct);
            }
        }

        var logged = collector.GetSnapshot()
            .Select(record => string.Join(
                "\n",
                [
                    record.Message,
                    record.Exception?.ToString() ?? string.Empty,
                    .. record.StateTexts(),
                    .. record.Scopes.Select(scope => scope?.ToString() ?? string.Empty),
                ]))
            .ToList();

        Assert.NotEmpty(logged);
        Assert.Contains(logged, text => text.Contains("+54 9 351 •••• 0303", StringComparison.Ordinal));

        string[] secrets = [AccessToken, Code, LinkToken, LinkUrl, To.Value, To.Value[1..]];
        var leaks = secrets
            .SelectMany(secret => logged.Where(text => text.Contains(secret, StringComparison.Ordinal)).Select(text => secret + " in: " + text))
            .ToList();

        Assert.True(leaks.Count == 0, string.Join(Environment.NewLine + "---" + Environment.NewLine, leaks));
    }

    private static ServiceProvider BuildProvider(FakeMetaHandler handler, TimeProvider clock, InMemorySource source)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["WhatsApp:PhoneNumberId"] = "1234567890",
                ["WhatsApp:AccessToken"] = AccessToken,
                ["WhatsApp:ApplyMessageRetentionInBackground"] = "false",
                ["WhatsApp:ProcessOutgoingInBackground"] = "false",
                ["WhatsApp:ProcessAccessInBackground"] = "false",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddFakeLogging());
        services.AddSingleton(clock);
        services.AddSingleton<IPhoneNumberParser, LibPhoneNumberParser>();
        services.AddSingleton<IHostApplicationLifetime, ActiveLifetime>();
        services.AddSingleton<IWhatsAppDeliveryService, NoOpDeliveryService>();

        services.ConfigureHttpClientDefaults(http => http.AddStandardResilienceHandler());

        services.AddSingleton<IWhatsAppDispatchCoordinator, ImmediateCoordinator>();
        services.AddDataProtection().UseEphemeralDataProtectionProvider();
        services.AddWhatsAppInfrastructure(configuration);
        services.Replace(ServiceDescriptor.Singleton<IDurableDeliverySource<WhatsAppOutboundMessage>>(source));
        services.AddHttpClient(WhatsAppInfrastructureRegistration.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler);

        return services.BuildServiceProvider();
    }

    private sealed class ActiveLifetime : IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;
        public CancellationToken ApplicationStopping => CancellationToken.None;
        public CancellationToken ApplicationStopped => CancellationToken.None;
        public void StopApplication() { }
    }

    private sealed class NoOpDeliveryService : IWhatsAppDeliveryService
    {
        public Task<Result> RecordSentAsync(WhatsAppOutboundMessage message, string waMessageId, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());
        public Task<Result> RecordUnsentAsync(WhatsAppOutboundMessage message, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());
        public Task<Result> RecordUncertainAsync(WhatsAppOutboundMessage message, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());
    }

    private sealed class ImmediateCoordinator : IWhatsAppDispatchCoordinator
    {
        public Task<IWhatsAppDispatchLease> AcquireAsync(PhoneNumber to, CancellationToken cancellationToken) =>
            Task.FromResult<IWhatsAppDispatchLease>(new Lease());

        public async Task<IWhatsAppDispatchLease?> TryAcquireAsync(PhoneNumber recipient, CancellationToken cancellationToken) =>
            await AcquireAsync(recipient, cancellationToken);

        private sealed class Lease : IWhatsAppDispatchLease
        {
            public CancellationToken LostOwnership => CancellationToken.None;
            public void MarkProviderInvoked() { }
            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class InMemorySource(TimeProvider clock, params WhatsAppOutboundMessage[] initial)
        : IDurableDeliverySource<WhatsAppOutboundMessage>
    {
        private readonly List<Entry> _entries = initial
            .Select((message, index) => new Entry(Guid.CreateVersion7(), index, message))
            .ToList();

        public bool HasPending => _entries.Count > 0;

        public TimeSpan? NextReadyWait
        {
            get
            {
                var next = _entries.Where(entry => !entry.Claimed).Min(entry => entry.AvailableAtUtc);
                if (next is null) return null;
                var wait = next.Value - clock.GetUtcNow().UtcDateTime;
                return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
            }
        }

        public Task<ClaimedDelivery<WhatsAppOutboundMessage>?> ClaimNextAsync(CancellationToken cancellationToken)
        {
            var now = clock.GetUtcNow().UtcDateTime;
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
            entry.Claimed = false;
            entry.AvailableAtUtc = clock.GetUtcNow().UtcDateTime + wait;
            entry.SendFailures++;
            return Task.FromResult(DeliveryRetry.Waits);
        }

        public Task<DeliveryRetry> DeferAsync(Guid id, TimeSpan wait, CancellationToken cancellationToken)
        {
            if (_entries.FirstOrDefault(entry => entry.Id == id) is not { } entry) return Task.FromResult(DeliveryRetry.NotReturned);
            entry.Claimed = false;
            entry.AvailableAtUtc = clock.GetUtcNow().UtcDateTime + wait;
            return Task.FromResult(DeliveryRetry.Waits);
        }

        private sealed class Entry(Guid id, int order, WhatsAppOutboundMessage message)
        {
            public Guid Id { get; } = id;
            public int Order { get; } = order;
            public WhatsAppOutboundMessage Message { get; } = message;
            public bool Claimed { get; set; }
            public DateTime? AvailableAtUtc { get; set; }
            public int SendFailures { get; set; }
        }
    }
}
