using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Emails;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

public sealed class WhatsAppSendQueueTests
{
    private static readonly PhoneNumber To = PhoneNumber.Create("+5493411234567").Value;

    /// <summary>Encolar nunca espera: con la cola llena, el mensaje no entra y quien llama se entera.</summary>
    [Fact]
    public async Task A_full_queue_rejects_the_message_without_waiting_and_logs_it()
    {
        var logger = new FakeLogger<WhatsAppSendQueue>();
        var sendQueue = new WhatsAppSendQueue(Options.Create(new WhatsAppOptions { QueueCapacity = 2 }), logger);

        var accepted = new List<bool>(3);
        for (var index = 0; index < 3; index++)
        {
            accepted.Add(await sendQueue.TryEnqueueAsync(new WhatsAppTextMessage(To, "Hola"), TestContext.Current.CancellationToken));
        }

        Assert.Equal([true, true, false], accepted);
        var record = Assert.Single(logger.Collector.GetSnapshot());
        Assert.Equal(LogLevel.Warning, record.Level);
        Assert.DoesNotContain(To.Value, record.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_default_capacity_is_the_same_as_the_email_queue()
    {
        Assert.Equal(new EmailOptions().QueueCapacity, new WhatsAppOptions().QueueCapacity);
    }
}
