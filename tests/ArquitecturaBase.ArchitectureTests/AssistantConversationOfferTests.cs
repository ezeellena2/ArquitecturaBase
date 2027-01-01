using ArquitecturaBase.TestSupport;

namespace ArquitecturaBase.ArchitectureTests;

public sealed class AssistantConversationOfferTests
{
    // New definitions, even a new version of an existing capability, need an explicit decision.
    // Agent and history are preloads, and a conversational load has its own fixed context.
    private static readonly string[] NotOffered =
    [
        "business.information@1", "roles.list@1", "roles.permissions@1", "system.help@1", "users.summary@1",
        "mcp.tool@1", "helpdesk.classify@1", "helpdesk.propose-request@2", "forms.library.standards@1", "forms.documents.form@1",
        "forms.authoring.propose-form@1", "forms.authoring.propose-catalog@1",
        "whatsapp.agent@1", "whatsapp.agent@2", "whatsapp.agent-history@1", "whatsapp.reply@1", "whatsapp.draft-reply@1",
        "whatsapp.draft-reply@3", "whatsapp.form-load@1", "whatsapp.form-load.propose@1",
    ];

    [Fact]
    public void Every_registered_version_declares_its_turns_or_is_explicitly_excluded()
    {
        var definitions = ModuleApplicationRegistration.CapabilityDefinitions();
        foreach (var definition in definitions)
        {
            var key = $"{definition.Id}@{definition.Version}";
            Assert.True(NotOffered.Contains(key) == (definition.Conversation.Count == 0), key);
        }
    }

    [Fact]
    public void Older_versions_keep_the_role_and_only_one_version_is_offered()
    {
        foreach (var versions in ModuleApplicationRegistration.CapabilityDefinitions().GroupBy(definition => definition.Id))
        {
            Assert.Single(versions.Select(version => version.Role).Distinct());
            Assert.True(versions.Count(version => version.Conversation.Count > 0) <= 1, versions.Key);
        }
    }
}
