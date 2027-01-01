using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.TestSupport;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed partial class WhatsAppAssistantOfferTests
{
    // Check installation through separate ports, never through the declarations under test.
    // Add only the modules: the core would also register unavailable implementations.
    private static (bool Forms, bool Support, bool Read) InstalledOwners()
    {
        var modules = new ServiceCollection();
        ModuleApplicationRegistration.AddAll(modules);
        return (Has<IStructuredFormSource>(), Has<ISupportRequestChannel>(), Has<IExternalDataReader>());

        bool Has<T>() => modules.Any(service => service.ServiceType == typeof(T));
    }

    // Keep the other turns and sealed versions in the independent channel fixtures in sync with their owners.
    [Fact]
    public void Simulated_owners_match_the_roles_and_turns_of_their_registered_versions()
    {
        var (forms, support, _) = InstalledOwners();
        var declarations = ModuleApplicationRegistration.CapabilityDefinitions();
        if (forms)
            foreach (var simulated in FakeInstalledAssistantCapabilities.Forms.Definitions)
            {
                var registered = Assert.Single(declarations, item => item.Id == simulated.Id && item.Version == simulated.Version);
                Assert.Equal(simulated.Role, registered.Role);
                Assert.Equal(simulated.Conversation, registered.Conversation);
            }

        if (support)
        {
            var simulated = FakeInstalledAssistantCapabilities.Support.Definitions.OrderBy(item => item.Version);
            var registered = declarations.Where(item => item.Role == AssistantCapabilityRole.SupportRequest).OrderBy(item => item.Version);
            Assert.Equal(simulated.Select(item => item.Version), registered.Select(item => item.Version));
            foreach (var (expected, actual) in simulated.Zip(registered))
                Assert.Equal(expected.Conversation, actual.Conversation);
        }
    }

    [Fact]
    public async Task The_registered_personal_query_comes_last_after_the_agent_and_support()
    {
        var (forms, support, read) = InstalledOwners();
        var host = Conversation(agent: true, support);
        var h = host.Context;
        h.Sources.Clear();
        var declarations = ModuleApplicationRegistration.CapabilityDefinitions();
        // The support access double returns its own id. Keep the owner's version, role and places.
        h.Sources.Add(new FakeInstalledAssistantCapabilities([.. declarations
            .Where(item => item.Id != "business_query")
            .Select(item => item.Role == AssistantCapabilityRole.SupportRequest
                ? item with { Id = FakeSupportRequestChannel.Capability.Id } : item)]));
        if (read)
        {
            var query = Assert.Single(declarations, item => item.Id == "business_query");
            h.Sources.Add(new FakePersonalReadSource { Definitions = [query] });
            h.Permissions.Permissions[h.Subject.Id] = ["externaldatabases.query"];
        }

        var expected = (forms ? Automatic : AgentWithoutForms) + (support ? Support : "") + (read ? Query : "");
        AssertOffer(await MessageAsync(host, host.Reader.Source!), expected, forms ? Preloads : AgentAndHistory, 2);
    }

    [Fact]
    public async Task A_capture_uses_the_registered_suggestions_or_keeps_only_references_without_the_owner()
    {
        var h = new WhatsAppAssistantContextFixture(withForms: false);
        h.Sources.Clear();
        h.Sources.Add(new FakeInstalledAssistantCapabilities(ModuleApplicationRegistration.CapabilityDefinitions()));
        await AssertCaptureAsync(h, InstalledOwners().Forms, automatic: false);
    }
}
