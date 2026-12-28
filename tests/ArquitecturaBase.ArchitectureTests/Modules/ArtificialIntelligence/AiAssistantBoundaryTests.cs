using System.Reflection;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests.Modules.ArtificialIntelligence;

public sealed class AiAssistantBoundaryTests
{
    [Fact]
    public void HTTP_assistant_contract_does_not_accept_identity_permissions_or_provider_configuration()
    {
        var contract = Assembly.Load("ArquitecturaBase.Api").GetType("ArquitecturaBase.Api.Modules.ArtificialIntelligence.Contracts.Assistant.SubmitAiAssistantTurnHttpRequest");
        Assert.NotNull(contract);
        // A dictated turn and one with a photo or a PDF name only the operation whose result the server takes.
        Assert.Equal(["AudioRequestId", "ConversationId", "DocumentRequestId", "ExpectedConnectionRevision", "ExpectedRevision", "Question", "RequestId"],
            contract.GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal));
        // IA4: a recording names only its request; the culture comes from the localization and the type from its bytes.
        var audio = Assembly.Load("ArquitecturaBase.Api").GetType("ArquitecturaBase.Api.Modules.ArtificialIntelligence.Contracts.Assistant.SubmitAiAssistantAudioHttpRequest");
        Assert.NotNull(audio);
        Assert.Equal(["File", "RequestId"], audio.GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal));
        // Stage 3: a photo or a PDF names only its request too; the descriptor and the reading are the server's.
        var document = Assembly.Load("ArquitecturaBase.Api").GetType("ArquitecturaBase.Api.Modules.ArtificialIntelligence.Contracts.Assistant.SubmitAiAssistantDocumentHttpRequest");
        Assert.NotNull(document);
        Assert.Equal(["File", "RequestId"], document.GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal));
        // Stage 2: a turn with a spreadsheet carries the turn's own fields and the file; the descriptor and the prepared sheet are the server's.
        var file = Assembly.Load("ArquitecturaBase.Api").GetType("ArquitecturaBase.Api.Modules.ArtificialIntelligence.Contracts.Assistant.SubmitAiAssistantFileTurnHttpRequest");
        Assert.NotNull(file);
        Assert.Equal(["AudioRequestId", "ConversationId", "ExpectedConnectionRevision", "ExpectedRevision", "File", "Question", "RequestId"],
            file.GetProperties().Select(property => property.Name).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Execution_does_not_save_or_call_another_service_writer()
    {
        const string services = "ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services.";
        // The service that orders the turn and its pieces.
        string[] engine = [services + "AiAssistantExecutionService", services + "AiAssistantObservationPolicy", services + "AiAssistantStepScopePolicy",
            services + "AiAssistantPreloadPolicy", services + "AiAssistantToolStepPolicy", services + "AiAssistantTechnicalOutputPolicy",
            services + "AiAssistantStepShapePolicy", services + "AiAssistantBusinessReadPolicy", services + "AiAssistantClosingPolicy",
            services + "AiAssistantContextPolicy", services + "AiAssistantTurnCheckPolicy", services + "AiAssistantTechnicalRequestPolicy",
            services + "AiAssistantHistoryReadPolicy", services + "AiAssistantToolListPolicy"];
        var calls = CallSites.Calls(typeof(IAiAssistantExecutionService).Assembly).Where(call => engine.Contains(call.Owner)).ToArray();
        Assert.All(engine, owner => Assert.Contains(calls, call => call.Owner == owner));
        Assert.DoesNotContain(calls, call => call.Method == "ExecuteInTransactionAsync"
            || call.DeclaringType == typeof(IAiAssistantDispatchService).FullName
            || call.DeclaringType == typeof(IAiAssistantService).FullName);
        Assert.Contains(calls, call => call.DeclaringType == typeof(ILlmConversationClient).FullName && call.Method == "SendAsync");
    }

    [Fact]
    public void Audio_transport_is_consumed_only_by_the_existing_provider_adapter()
    {
        var calls = CallSites.Calls(Assembly.Load("ArquitecturaBase.Infrastructure"))
            .Where(call => call.DeclaringType == typeof(ILlmAudioTranscriptionClient).FullName && call.Method == "TranscribeAsync").ToArray();
        Assert.NotEmpty(calls);
        Assert.All(calls, call => Assert.Equal("ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.LlmConversationClient", call.Owner));
    }

    [Fact]
    public void Document_transport_is_consumed_only_by_the_existing_provider_adapter()
    {
        var calls = CallSites.Calls(Assembly.Load("ArquitecturaBase.Infrastructure"))
            .Concat(CallSites.Calls(typeof(ILlmDocumentReadingClient).Assembly))
            .Where(call => call.DeclaringType == typeof(ILlmDocumentReadingClient).FullName && call.Method == "ReadAsync").ToArray();
        Assert.NotEmpty(calls);
        Assert.All(calls, call => Assert.Equal("ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.LlmConversationClient", call.Owner));
    }

    [Fact]
    public void Assistant_HTTP_service_never_dispatches_provider_generation()
    {
        var calls = CallSites.Calls(typeof(IAiAssistantService).Assembly)
            .Where(call => call.Owner == "ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services.AiAssistantService").ToArray();
        Assert.NotEmpty(calls);
        Assert.DoesNotContain(calls, call => call.DeclaringType == typeof(ILlmConversationClient).FullName
            || call.DeclaringType == typeof(IAiAssistantExecutionService).FullName);
    }

    [Fact]
    public void Conversation_and_provider_content_have_redacted_string_representations()
    {
        var submit = new SubmitAiAssistantTurnRequest(Guid.NewGuid(), null, null, 1, "private-question", "es");
        Assert.DoesNotContain("private-question", submit.ToString(), StringComparison.Ordinal);
        var provider = new LlmConversationRequest(default, "model", "private-key", "private-prompt", [], [], [], null, 10, 100, 100);
        Assert.DoesNotContain("private-key", provider.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("private-prompt", provider.ToString(), StringComparison.Ordinal);
        var reading = new LlmDocumentReadingRequest(default, "model", "private-key", "private-instructions", "private-bytes"u8.ToArray(), "application/pdf", 10, 100, 10);
        Assert.DoesNotContain("private-key", reading.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("private-instructions", reading.ToString(), StringComparison.Ordinal);
    }
}
