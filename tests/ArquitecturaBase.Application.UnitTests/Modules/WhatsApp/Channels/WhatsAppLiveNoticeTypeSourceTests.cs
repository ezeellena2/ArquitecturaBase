using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Channels;

public sealed class WhatsAppLiveNoticeTypeSourceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(WhatsAppLiveNotices.Chat)]
    [InlineData(WhatsAppLiveNotices.Thread)]
    [InlineData(WhatsAppLiveNotices.ReadState)]
    public void Declares_each_chat_notice_requiring_whatsapp_read_and_composes_with_permission_catalog(string type)
    {
        var permissionCatalog = new PermissionCatalog([new WhatsAppPermissionCatalogSource()]);
        var source = new WhatsAppLiveNoticeTypeSource();
        var catalog = new LiveNoticeCatalog(permissionCatalog, [source]);

        Assert.True(catalog.Contains(type));
        Assert.Equal([WhatsAppPermissions.Read], catalog.RequiredPermissions(type));
    }

    [Fact]
    public async Task Completion_signal_publishes_a_thread_live_notice_alongside_wolverine_inbound_pending()
    {
        var contactId = Guid.CreateVersion7();
        var requestId = Guid.CreateVersion7();
        var reader = new FakeWhatsAppAssistantReader();
        reader.OperationContacts[requestId] = contactId;
        var outbox = new CapturingMessageOutbox();
        var liveOutbox = new CapturingLiveNoticeOutbox();
        var signal = new WhatsAppAssistantOperationCompletionSignal(reader, outbox, liveOutbox);

        await signal.NotifyAsync("whatsapp-manual", requestId, channelConversationId: null, Ct);
        await signal.NotifyAsync("home-assistant", requestId, channelConversationId: contactId, Ct);

        var wolverine = Assert.Single(outbox.Published);
        Assert.Equal(new WhatsAppInboundPending(contactId), wolverine);

        // Closing an operation changes the conversation's content, not its row in the inbox: only the open thread reads again.
        var live = Assert.Single(liveOutbox.Published);
        Assert.Equal(WhatsAppLiveNotices.Thread, live.Type);
        Assert.Equal(contactId, live.Id);
        Assert.Equal(LiveNoticeAudienceKind.Permitted, live.AudienceKind);
    }

    private sealed class CapturingMessageOutbox : IMessageOutbox
    {
        public List<object> Published { get; } = [];
        public void Publish<TMessage>(TMessage message) where TMessage : class => Published.Add(message);
        public void Schedule<TMessage>(TMessage message, DateTimeOffset at) where TMessage : class => Published.Add(message);
    }

    private sealed class CapturingLiveNoticeOutbox : ILiveNoticeOutbox
    {
        public List<LiveNotice> Published { get; } = [];
        public void Publish(LiveNotice notice) => Published.Add(notice);
        public void NotifyPermissionsChanged(Guid? userId = null) { }
        public void DisconnectUser(Guid userId) { }
    }
}
