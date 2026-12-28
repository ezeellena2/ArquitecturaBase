using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

internal static class WhatsAppAssistantTurnFixture
{
    public static WhatsAppAssistantDispatchService Create(WhatsAppAssistantSuggestionFixture host,
        WhatsAppAssistantAutomaticPolicy? automatic = null, WhatsAppConversationalLoadTurnPolicy? turns = null,
        ILogger<WhatsAppAssistantDispatchService>? logger = null) =>
        new(host.Context.Policy, new(host.Reader, host.Assistant, host.Forms, host.Context.Clock, host.Presentation, turns),
            host.Reader, host.Requests, host.Conversation, host.UnitOfWork, automatic ?? WhatsAppAssistantAcceptanceFixture.CreateAutomatic(host),
            logger ?? NullLogger<WhatsAppAssistantDispatchService>.Instance);
}
