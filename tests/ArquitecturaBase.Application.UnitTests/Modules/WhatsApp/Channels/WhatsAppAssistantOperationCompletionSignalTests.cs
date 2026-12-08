using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Channels;

/// <summary>
/// ADR 0039: el cierre de una operación de un canal de WhatsApp despierta la entrada de su contacto con un aviso en la unidad de
/// trabajo del cierre. Atención manual trae el contacto como conversación del canal; lo demás lo encuentra por el pedido.
/// </summary>
public sealed class WhatsAppAssistantOperationCompletionSignalTests
{
    private static readonly Guid ContactId = Guid.NewGuid();
    private static readonly Guid RequestId = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("whatsapp-assistant", 1)]
    [InlineData("whatsapp-manual", 1)]
    [InlineData("home", 0)]
    [InlineData("fixture-channel", 0)]
    [InlineData("whatsapp-assistant-other", 0)]
    [InlineData("WHATSAPP-ASSISTANT", 0)]
    [InlineData("", 0)]
    public async Task Only_the_channels_owned_by_WhatsApp_wake_the_inbound_of_their_contact(string channelId, int expected)
    {
        var host = new Host { OperationContact = ContactId };

        await host.NotifyAsync(channelId, null);

        Assert.Equal(Enumerable.Repeat(new WhatsAppInboundPending(ContactId), expected), host.Outbox.Published);
    }

    [Fact]
    public async Task A_manual_turn_names_its_contact_as_the_conversation_of_the_channel()
    {
        var host = new Host();

        await host.NotifyAsync("whatsapp-manual", ContactId);

        Assert.Equal(new WhatsAppInboundPending(ContactId), Assert.Single(host.Outbox.Published));
        Assert.Empty(host.Reader.OperationLookups);
    }

    [Fact]
    public async Task An_automatic_turn_finds_its_contact_by_the_request_of_the_operation()
    {
        var host = new Host { OperationContact = ContactId };

        await host.NotifyAsync("whatsapp-assistant", null);

        Assert.Equal(new WhatsAppInboundPending(ContactId), Assert.Single(host.Outbox.Published));
        Assert.Equal(RequestId, Assert.Single(host.Reader.OperationLookups));
    }

    [Fact]
    public async Task An_operation_that_is_not_of_the_channel_wakes_nobody()
    {
        var host = new Host { OperationContact = null };

        await host.NotifyAsync("whatsapp-assistant", null);

        Assert.Empty(host.Outbox.Published);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_module_replaces_the_disabled_signal_once_in_either_registration_order(bool moduleFirst)
    {
        var host = new Host { OperationContact = ContactId };
        var services = new ServiceCollection()
            .AddScoped<IWhatsAppAssistantReader>(_ => host.Reader)
            .AddScoped<IMessageOutbox>(_ => host.Outbox);
        if (moduleFirst) services.AddWhatsAppApplication().AddApplication();
        else services.AddApplication().AddWhatsAppApplication();
        services.AddWhatsAppApplication();
        var descriptor = Assert.Single(services, service =>
            service.ServiceType == typeof(IAssistantOperationCompletionSignal)
            && service.ImplementationType == typeof(WhatsAppAssistantOperationCompletionSignal));
        Assert.Equal(ServiceLifetime.Scoped, descriptor.Lifetime);
        await using var provider = services.BuildServiceProvider();
        await using var scope = provider.CreateAsyncScope();

        await host.InUnitOfWorkAsync(async ct =>
        {
            foreach (var signal in scope.ServiceProvider.GetServices<IAssistantOperationCompletionSignal>())
            {
                await signal.NotifyAsync("whatsapp-assistant", RequestId, null, ct);
            }
        });

        Assert.Equal(new WhatsAppInboundPending(ContactId), Assert.Single(host.Outbox.Published));
    }

    private sealed class Host
    {
        private readonly FakeUnitOfWork _unitOfWork = new();

        public Host() => Outbox = new FakeMessageOutbox(_unitOfWork);

        public FakeMessageOutbox Outbox { get; }

        public FakeWhatsAppAssistantReader Reader { get; } = new();

        public Guid? OperationContact
        {
            set => Reader.OperationContacts[RequestId] = value;
        }

        public Task<Result> NotifyAsync(string channelId, Guid? conversationId) =>
            InUnitOfWorkAsync(ct => new WhatsAppAssistantOperationCompletionSignal(Reader, Outbox).NotifyAsync(channelId, RequestId, conversationId, ct));

        public Task<Result> InUnitOfWorkAsync(Func<CancellationToken, Task> notify) =>
            _unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await notify(ct);
                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct);
    }
}
