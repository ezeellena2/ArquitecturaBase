using ArquitecturaBase.Application;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.ArchitectureTests;

public sealed class AssistantConversationOfferTests
{
    // New definitions, even a new version of an existing capability, need an explicit decision.
    // Agent and history are preloads, and a conversational load has its own fixed context.
    private static readonly string[] NotOffered =
    [
        "business.information@1", "roles.list@1", "roles.permissions@1", "system.help@1", "users.summary@1",
        "mcp.tool@1", "helpdesk.classify@1", "forms.library.standards@1", "forms.documents.form@1",
        "forms.authoring.propose-form@1", "forms.authoring.propose-catalog@1",
        "whatsapp.agent@1", "whatsapp.agent@2", "whatsapp.agent-history@1", "whatsapp.reply@1", "whatsapp.draft-reply@1",
        "whatsapp.form-load@1", "whatsapp.form-load.propose@1",
    ];

    [Fact]
    public void Every_registered_version_declares_its_turns_or_is_explicitly_excluded()
    {
        var services = new ServiceCollection();
        services.AddApplication();
        ModuleApplicationRegistration.AddAll(services);
        var definitions = services.Where(service => service.ServiceType == typeof(IAssistantCapabilitySource))
            .SelectMany(service => Definitions(service.ImplementationType!)).ToArray();

        Assert.NotEmpty(definitions);
        foreach (var definition in definitions)
        {
            var key = $"{definition.Id}@{definition.Version}";
            Assert.True(NotOffered.Contains(key) == (definition.Conversation.Count == 0), key);
        }
    }

    // Read only the declarations. No database, provider or execution dependencies are needed.
    private static IReadOnlyList<AssistantCapabilityDefinition> Definitions(Type source)
    {
        var constructor = Assert.Single(source.GetConstructors());
        return ((IAssistantCapabilitySource)constructor.Invoke(new object?[constructor.GetParameters().Length])).Definitions;
    }
}
