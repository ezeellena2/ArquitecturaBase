using System.Net;
using System.Net.Http.Headers;
using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>
/// ADR 0050 (MW2b): un mensaje que guarda el webhook despierta la vuelta de la entrada de su contacto con un aviso de RabbitMQ, sin
/// un procesador que busque trabajo cada 2 o 30 s; si la vuelta pide otra enseguida, la hay; los avisos de un mismo contacto van de a
/// uno, en su partición; y al arrancar, un contacto que quedó con algo pendiente recibe el suyo. La vuelta es una sonda: lo que hace
/// con el contacto lo prueban sus tests. La base es la de la colección, así que al arrancar llegan también los avisos de lo que
/// otros tests dejaron pendiente: la sonda sólo mira el contacto del test.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppInboundPendingTests(ApiFactory factory)
{
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_saved_message_wakes_the_round_of_its_contact()
    {
        var probe = new RoundProbe([null]);
        await using var api = Api(probe);
        var waId = probe.Follow(api);

        await PostTextAsync(api, waId, "hola");

        var contactId = await probe.NextAsync(Promptly, Ct);
        Assert.Equal(contactId, await ContactOfAsync(api, waId));
    }

    [Fact]
    public async Task A_round_that_asks_for_another_one_at_once_gets_it()
    {
        var probe = new RoundProbe([TimeSpan.Zero, null]);
        await using var api = Api(probe);
        var waId = probe.Follow(api);

        await PostTextAsync(api, waId, "hola");

        var first = await probe.NextAsync(Promptly, Ct);
        Assert.Equal(first, await probe.NextAsync(Promptly, Ct));
    }

    [Fact]
    public async Task Two_notices_of_the_same_contact_never_run_at_the_same_time()
    {
        var probe = new RoundProbe([null, null]) { Hold = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        await using var api = Api(probe);
        var waId = probe.Follow(api);

        await PostTextAsync(api, waId, "hola");
        var contactId = await probe.NextAsync(Promptly, Ct);
        await PostTextAsync(api, waId, "¿estás?");
        await Task.Delay(TimeSpan.FromMilliseconds(500), Ct);

        Assert.Equal(1, probe.Rounds);
        probe.Hold.SetResult();
        Assert.Equal(contactId, await probe.NextAsync(Promptly, Ct));
        Assert.Equal(1, probe.MostAtOnce);
    }

    [Fact]
    public async Task A_contact_left_pending_gets_its_notice_when_the_api_starts()
    {
        // El webhook publica el aviso. En el host compartido la entrada queda sin consumidor.
        var waId = MetaWebhook.UniqueWaId();
        await PostTextAsync(factory, waId, "hola");
        var contactId = await ContactOfAsync(factory, waId);
        await DispatchProbe.CompleteContactNoticesBeforeRestartAsync(factory.Services, "whatsapp-inbound-", contactId, Ct);

        var probe = new RoundProbe([]) { Target = (id, _) => Task.FromResult(id == contactId) };
        await using var api = Api(probe);
        _ = api.Server;

        Assert.Equal(contactId, await probe.NextAsync(Promptly, Ct));
    }

    private WebApplicationFactory<Program> Api(RoundProbe probe) => factory.WithWebHostBuilder(builder => builder
        .UseSetting("WhatsApp:ProcessInboundInBackground", "true")
        .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IWhatsAppInboundRoundService>(probe))));

    private async Task PostTextAsync(WebApplicationFactory<Program> api, string waId, string text)
    {
        var inbound = MetaWebhook.Text(MetaWebhook.UniqueWaMessageId(), waId, null, factory.Clock.GetUtcNow().UtcDateTime, text);
        var body = MetaWebhook.Build(contacts: [MetaWebhook.Contact(waId, null, "Persona")], messages: [inbound]);

        using var client = api.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/webhooks/whatsapp", UriKind.Relative))
        {
            Content = new ByteArrayContent(body),
        };
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        request.Headers.Add("X-Hub-Signature-256", MetaWebhook.Sign(body));

        using var response = await client.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<Guid> ContactOfAsync(WebApplicationFactory<Program> api, string waId)
    {
        await using var scope = api.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking()
            .Where(contact => contact.WaId == waId).Select(contact => contact.Id).SingleAsync(Ct);
    }

    /// <summary>
    /// Anota cada vuelta del contacto del test, cuántas corren a la vez, y devuelve, en orden, lo que el test pide que diga cada una;
    /// la primera puede quedar retenida hasta que el test la suelte. Las de otros contactos terminan sin anotarse.
    /// </summary>
    private sealed class RoundProbe(TimeSpan?[] answers) : IWhatsAppInboundRoundService
    {
        private readonly Channel<Guid> _rounds = Channel.CreateUnbounded<Guid>();
        private int _count;
        private int _running;
        private int _mostAtOnce;

        public TaskCompletionSource? Hold { get; init; }
        public Func<Guid, CancellationToken, Task<bool>>? Target { get; set; }
        public int Rounds => Volatile.Read(ref _count);
        public int MostAtOnce => Volatile.Read(ref _mostAtOnce);

        /// <summary>El contacto del test es el del número que devuelve, buscado en la base del host.</summary>
        public string Follow(WebApplicationFactory<Program> api)
        {
            var waId = MetaWebhook.UniqueWaId();
            Target = async (contactId, cancellationToken) =>
            {
                await using var scope = api.Services.CreateAsyncScope();
                return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().AsNoTracking()
                    .AnyAsync(contact => contact.Id == contactId && contact.WaId == waId, cancellationToken);
            };
            return waId;
        }

        public async Task<TimeSpan?> ProcessContactAsync(Guid contactId, CancellationToken cancellationToken)
        {
            if (Target is not { } target || !await target(contactId, cancellationToken))
            {
                return null;
            }

            var round = Interlocked.Increment(ref _count);
            var running = Interlocked.Increment(ref _running);
            InterlockedMax(ref _mostAtOnce, running);
            _rounds.Writer.TryWrite(contactId);
            try
            {
                if (round == 1 && Hold is { } hold) await hold.Task.WaitAsync(cancellationToken);
                return round <= answers.Length ? answers[round - 1] : null;
            }
            finally
            {
                Interlocked.Decrement(ref _running);
            }
        }

        public async Task<Guid> NextAsync(TimeSpan patience, CancellationToken cancellationToken)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(patience);
            return await _rounds.Reader.ReadAsync(timeout.Token);
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;
            while ((current = Volatile.Read(ref target)) < value && Interlocked.CompareExchange(ref target, value, current) != current)
            {
            }
        }
    }
}
