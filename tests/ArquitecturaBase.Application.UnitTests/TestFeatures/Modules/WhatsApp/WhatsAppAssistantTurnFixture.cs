using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

internal sealed class WhatsAppAssistantTurnFixture
{
    public WhatsAppAssistantAutomaticPolicy Automatic { get; }
    public WhatsAppAssistantDispatchService Dispatch { get; }

    public static WhatsAppAssistantDispatchService Create(WhatsAppAssistantSuggestionFixture host) =>
        new WhatsAppAssistantTurnFixture(host).Dispatch;

    public WhatsAppAssistantTurnFixture(WhatsAppAssistantSuggestionFixture host,
        WhatsAppAssistantTerminalPolicy? terminals = null, WhatsAppAssistantDocumentPolicy? documents = null,
        WhatsAppAssistantSpreadsheetPolicy? spreadsheets = null, WhatsAppAssistantLoadAcceptancePolicy? loadAcceptance = null,
        WhatsAppAssistantSupportPolicy? support = null,
        WhatsAppAssistantAcceptancePolicy? acceptance = null, WhatsAppAssistantOfferCapacityPolicy? capacity = null,
        IWhatsAppAssistantAgentReader? agents = null, IWhatsAppAssistantHistoryReader? history = null,
        WhatsAppConversationalLoadTurnPolicy? turns = null,
        FakeLogger<WhatsAppAssistantDispatchService>? logger = null)
    {
        var access = host.Context.Policy;
        IStructuredConversationChannel[] channels = turns is null ? [] : [new WhatsAppConversationChannel()];
        var proposals = new WhatsAppAssistantSuggestionPolicy(host.Reader, host.Assistant, host.Forms, host.Context.Clock, host.Presentation, channels);
        terminals ??= new WhatsAppAssistantTerminalFixture { Support = support }.CreatePolicy(out spreadsheets);
        capacity ??= new(host.Reader, host.Agents, host.Context.Clock);
        var replies = WhatsAppAssistantAcceptanceFixture.CreateReply(host, agents, history);
        var taps = new WhatsAppAssistantCaseTapPolicy(agents ?? host.Agents, host.Conversation, host.Requests, host.Messages,
            WhatsAppAssistantAcceptanceFixture.CreateHandoffs(host, agents), replies, host.Context.Clock);
        Automatic = new(acceptance ?? WhatsAppAssistantAcceptanceFixture.Create(host), host.Reader, host.Context.Clock,
            host.Conversation, host.Messages, loadAcceptance ?? WhatsAppAssistantAcceptanceFixture.CreateLoads(host), capacity);

        ILogger<T> Log<T>() => logger is null ? NullLogger<T>.Instance : new FakeLogger<T>(logger.Collector);
        var guard = new WhatsAppAssistantTurnGuardPolicy(access, host.Reader, host.Conversation, host.Requests);
        var loads = new WhatsAppConversationalLoadApplyPolicy(guard, turns!, replies, host.Reader, host.Requests, access,
            host.Context.Clock, Log<WhatsAppConversationalLoadApplyPolicy>());
        var loadOpening = new WhatsAppConversationalLoadOpeningPolicy(host.Conversation, turns!, replies, host.Reader, channels, host.Context.Clock);
        var starts = new WhatsAppConversationalLoadStartPolicy(loadOpening, turns!, host.Conversation, Automatic, capacity, replies,
            host.Context.Clock, Log<WhatsAppConversationalLoadStartPolicy>());
        var terminalTurn = new WhatsAppAssistantTerminalTurnPolicy(terminals, spreadsheets!, Automatic, host.Reader,
            host.Context.Clock, Log<WhatsAppAssistantTerminalTurnPolicy>());
        var offers = new WhatsAppAssistantOfferTurnPolicy(Automatic, starts, replies, host.Context.Clock);
        var contexts = new WhatsAppAssistantTurnContextPolicy(access, terminals, documents ?? WhatsAppAssistantAcceptanceFixture.CreateDocuments(host));
        var messages = new WhatsAppAssistantNewMessagePolicy(host.Reader, host.Requests, Automatic, replies, loadOpening, contexts, host.Context.Clock);
        var captures = new WhatsAppAssistantCapturedTurnPolicy(host.Requests, access, proposals, Automatic, host.Reader, capacity, host.Context.Clock);
        var waiting = new WhatsAppAssistantWaitingTurnPolicy(guard, replies, loadOpening, capacity, host.Context.Clock);
        var choices = new WhatsAppAssistantChoicePolicy(host.Reader, host.Requests, access, Automatic, host.Conversation, host.Context.Clock);
        Dispatch = new(guard, proposals,
            new(host.Reader, host.Requests, taps, choices, captures, messages, waiting),
            new(host.Reader, proposals, Automatic, guard, loadOpening, loads, host.Context.Clock),
            new(host.Reader, proposals, choices, replies, loadOpening, terminalTurn, offers),
            new(guard, choices, replies, terminalTurn, offers, loads, host.Context.Clock),
            host.UnitOfWork, logger is null ? NullLogger<WhatsAppAssistantDispatchService>.Instance : logger);
    }
}
