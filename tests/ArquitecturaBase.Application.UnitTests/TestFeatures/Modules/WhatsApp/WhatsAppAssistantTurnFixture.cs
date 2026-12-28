using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

internal static class WhatsAppAssistantTurnFixture
{
    public static WhatsAppAssistantDispatchService Create(WhatsAppAssistantSuggestionFixture host,
        WhatsAppAssistantAutomaticPolicy? automatic = null, WhatsAppConversationalLoadTurnPolicy? turns = null,
        FakeLogger<WhatsAppAssistantDispatchService>? logger = null)
    {
        var access = host.Context.Policy;
        var proposals = new WhatsAppAssistantSuggestionPolicy(host.Reader, host.Assistant, host.Forms, host.Context.Clock, host.Presentation, turns);
        automatic ??= WhatsAppAssistantAcceptanceFixture.CreateAutomatic(host);

        ILogger<T> Log<T>() => logger is null ? NullLogger<T>.Instance : new FakeLogger<T>(logger.Collector);
        var loads = new WhatsAppConversationalLoadApplyPolicy(access, proposals, host.Reader, host.Requests, host.Conversation, automatic,
            Log<WhatsAppConversationalLoadApplyPolicy>());
        return new(
            new(access, proposals, host.Reader, host.Requests, host.Conversation, automatic),
            new(access, proposals, host.Reader, host.Requests, host.Conversation, automatic, loads),
            new(host.Reader, proposals, automatic, Log<WhatsAppAssistantOutcomePreparationPolicy>()),
            new(access, proposals, host.Reader, host.Requests, host.Conversation, automatic, loads),
            host.UnitOfWork, logger is null ? NullLogger<WhatsAppAssistantDispatchService>.Instance : logger);
    }
}
