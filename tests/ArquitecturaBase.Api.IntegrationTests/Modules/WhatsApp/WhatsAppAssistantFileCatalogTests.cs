using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

// Documents (task 3) with PostgreSQL: what the automatic assistant offers, from the list its access policy captures and the definitions
// the installed owners declare through the neutral port, by the rule each definition states for the turn's file. With every permission:
// 15 definitions without a file, 16 with a spreadsheet (the cap) and 11 with a document, which leaves out the import, the three text
// registrations and the missing form, all of the text circuit. The two capabilities of documents (task 9) go only with a turn that carries
// a document and take two of the free places. A test of a module cannot name the engine's catalog (ModuleBoundaryTests): the rule is the
// one the catalog applies.
[Collection(ApiTestGroup.Name)]
public sealed class WhatsAppAssistantFileCatalogTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_automatic_assistant_offers_fifteen_definitions_without_a_file_sixteen_with_a_spreadsheet_and_eleven_with_a_document()
    {
        await using var host = await WhatsAppAssistantScenario.CreateAsync(factory, Ct);
        var person = await host.ContactAsync(Ct, automatic: true);
        var (context, definitions) = await host.ScopeAsync(async services =>
        {
            var contact = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().SingleAsync(row => row.Id == person.ContactId, Ct);
            var captured = await services.GetRequiredService<WhatsAppAssistantAccessPolicy>().CaptureAsync(contact, null, Ct);
            Assert.True(captured.IsSuccess);
            var declared = services.GetServices<IAssistantCapabilitySource>().SelectMany(source => source.Definitions)
                .ToDictionary(definition => new AssistantCapabilityReference(definition.Id, definition.Version));
            return (captured.Value.Context, declared);
        });
        int Offered(AssistantAttachmentKind file) =>
            context.AllowedCapabilities.Count(reference => definitions[reference].OfferedWith(file)) + context.AllowedTerminals.Count;

        Assert.Equal((15, 16, 11), (Offered(AssistantAttachmentKind.None), Offered(AssistantAttachmentKind.Spreadsheet), Offered(AssistantAttachmentKind.Document)));
        Assert.Equal(["forms.assistant-candidates", "forms.authoring.propose-import", "forms.clarify-registration", "forms.missing-request.propose",
                "forms.propose-registration"],
            context.AllowedCapabilities.Where(reference => !definitions[reference].OfferedWith(AssistantAttachmentKind.Document))
                .Select(reference => reference.Id).Order(StringComparer.Ordinal));
    }

    // Task 9: a document with its request adds the two capabilities of documents to the conversation, and a document alone, of a person
    // who can load it, offers only them with the terminal. The worst case is the agent's context, whose draft is counted as if the profile
    // were qualified to draft: none passes the engine's sixteen definitions with the terminal. A spreadsheet to load (VC1-A) is 15, 16 with
    // the agent, and 3 alone.
    [Fact]
    public async Task A_document_adds_the_two_capabilities_of_documents_and_no_automatic_context_passes_sixteen_definitions()
    {
        await using var host = await WhatsAppAssistantScenario.CreateAsync(factory, Ct);
        var person = await host.ContactAsync(Ct, automatic: true);
        var (context, definitions) = await host.ScopeAsync(async services =>
        {
            var contact = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().SingleAsync(row => row.Id == person.ContactId, Ct);
            var captured = await services.GetRequiredService<WhatsAppAssistantAccessPolicy>().CaptureAsync(contact, null, Ct);
            Assert.True(captured.IsSuccess);
            var declared = services.GetServices<IAssistantCapabilitySource>().SelectMany(source => source.Definitions)
                .ToDictionary(definition => new AssistantCapabilityReference(definition.Id, definition.Version));
            return (captured.Value.Context, declared);
        });
        int Offered(AssistantChannelContext offered, AssistantAttachmentKind file) =>
            offered.AllowedCapabilities.Count(reference => definitions[reference].OfferedWith(file)) + offered.AllowedTerminals.Count;

        var counts = new[] { context, WhatsAppAssistantAccessPolicy.WithAgent(context, automatic: true) }.SelectMany(conversation => new[]
        {
            Offered(conversation, AssistantAttachmentKind.None),
            Offered(conversation, AssistantAttachmentKind.Spreadsheet),
            Offered(WhatsAppAssistantAccessPolicy.WithDocument(conversation), AssistantAttachmentKind.Document),
            Offered(WhatsAppAssistantAccessPolicy.ForDocument(conversation), AssistantAttachmentKind.Document),
            // VC1-A (task 29): a spreadsheet to load swaps the three that register with text for the two that load, or offers only them alone.
            Offered(WhatsAppAssistantAccessPolicy.WithSpreadsheet(conversation), AssistantAttachmentKind.Spreadsheet),
            Offered(WhatsAppAssistantAccessPolicy.ForSpreadsheet(conversation), AssistantAttachmentKind.Spreadsheet),
        }).ToArray();

        Assert.Equal([15, 16, 13, 3, 15, 3, 15, 16, 14, 3, 16, 3], counts);
        Assert.All(counts, count => Assert.InRange(count, 1, 16));
    }

    // Fase 7: when the person may request support, the automatic conversation adds the support proposal capability, except on spreadsheet
    // turns, so no turn passes the engine's cap of sixteen definitions.
    [Fact]
    public async Task With_support_allowed_the_automatic_assistant_omits_it_with_a_spreadsheet_and_never_passes_sixteen_definitions()
    {
        var supportCapability = new AssistantCapabilityReference("support.propose-request", 1);
        var support = new NeutralSupportDouble(supportCapability);
        var supportSource = new NeutralSupportCapabilitySource(supportCapability);
        await using var host = await WhatsAppAssistantScenario.CreateAsync(factory, Ct, builder => builder.ConfigureTestServices(services =>
        {
            services.Replace(ServiceDescriptor.Singleton<ISupportRequestChannel>(support));
            services.AddSingleton<IAssistantCapabilitySource>(supportSource);
        }));
        var person = await host.ContactAsync(Ct, automatic: true);
        var (withoutSpreadsheet, withSpreadsheet, definitions) = await host.ScopeAsync(async services =>
        {
            var contact = await services.GetRequiredService<ApplicationDbContext>().Set<WhatsAppContact>().SingleAsync(row => row.Id == person.ContactId, Ct);
            var normal = await services.GetRequiredService<WhatsAppAssistantAccessPolicy>().CaptureAsync(contact, null, Ct);
            var sheet = await services.GetRequiredService<WhatsAppAssistantAccessPolicy>().CaptureAsync(contact, null, Ct, spreadsheet: true);
            Assert.True(normal.IsSuccess);
            Assert.True(sheet.IsSuccess);
            var declared = services.GetServices<IAssistantCapabilitySource>().SelectMany(source => source.Definitions)
                .ToDictionary(definition => new AssistantCapabilityReference(definition.Id, definition.Version));
            return (normal.Value.Context, sheet.Value.Context, declared);
        });
        int Offered(AssistantChannelContext offered, AssistantAttachmentKind file) =>
            offered.AllowedCapabilities.Count(reference => definitions[reference].OfferedWith(file)) + offered.AllowedTerminals.Count;

        Assert.Contains(supportCapability, withoutSpreadsheet.AllowedCapabilities);
        Assert.DoesNotContain(supportCapability, withSpreadsheet.AllowedCapabilities);

        var counts = new[]
        {
            Offered(withoutSpreadsheet, AssistantAttachmentKind.None),
            Offered(withSpreadsheet, AssistantAttachmentKind.Spreadsheet),
            Offered(WhatsAppAssistantAccessPolicy.WithDocument(withoutSpreadsheet), AssistantAttachmentKind.Document),
            Offered(WhatsAppAssistantAccessPolicy.ForDocument(withoutSpreadsheet, photo: true), AssistantAttachmentKind.Document),
            Offered(WhatsAppAssistantAccessPolicy.ForDocument(withoutSpreadsheet, photo: false), AssistantAttachmentKind.Document),
            Offered(WhatsAppAssistantAccessPolicy.WithSpreadsheet(withoutSpreadsheet), AssistantAttachmentKind.Spreadsheet),
            Offered(WhatsAppAssistantAccessPolicy.ForSpreadsheet(withoutSpreadsheet), AssistantAttachmentKind.Spreadsheet),
            Offered(WhatsAppAssistantAccessPolicy.WithAgent(withoutSpreadsheet, automatic: true), AssistantAttachmentKind.None),
            Offered(WhatsAppAssistantAccessPolicy.WithAgent(withSpreadsheet, automatic: true), AssistantAttachmentKind.Spreadsheet),
            Offered(WhatsAppAssistantAccessPolicy.WithDocument(WhatsAppAssistantAccessPolicy.WithAgent(withoutSpreadsheet, automatic: true)), AssistantAttachmentKind.Document),
            Offered(WhatsAppAssistantAccessPolicy.ForDocument(WhatsAppAssistantAccessPolicy.WithAgent(withoutSpreadsheet, automatic: true), photo: true), AssistantAttachmentKind.Document),
            Offered(WhatsAppAssistantAccessPolicy.ForDocument(WhatsAppAssistantAccessPolicy.WithAgent(withoutSpreadsheet, automatic: true), photo: false), AssistantAttachmentKind.Document),
            Offered(WhatsAppAssistantAccessPolicy.WithSpreadsheet(WhatsAppAssistantAccessPolicy.WithAgent(withoutSpreadsheet, automatic: true)), AssistantAttachmentKind.Spreadsheet),
            Offered(WhatsAppAssistantAccessPolicy.ForSpreadsheet(WhatsAppAssistantAccessPolicy.WithAgent(withoutSpreadsheet, automatic: true)), AssistantAttachmentKind.Spreadsheet),
        };

        Assert.Equal([16, 16, 14, 4, 3, 15, 3, 16, 16, 15, 4, 3, 16, 3], counts);
        Assert.All(counts, count => Assert.InRange(count, 1, 16));
    }

    private sealed class NeutralSupportDouble(AssistantCapabilityReference capability) : ISupportRequestChannel
    {
        public Task<SupportRequestAccess> FindAccessAsync(Guid requesterUserId, CancellationToken cancellationToken) =>
            Task.FromResult(new SupportRequestAccess(SupportRequestChannelAvailability.Available, true, capability, new(5, 5_000_000, 120, 4000)));
        public Task<ArquitecturaBase.Domain.Results.Result<SupportRequestCreatedResponse>> CreateAsync(SupportRequestCreationRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class NeutralSupportCapabilitySource(AssistantCapabilityReference capability) : IAssistantCapabilitySource
    {
        public IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; } =
        [
            new(capability.Id, capability.Version, AssistantCapabilityKind.Proposal, "Neutral support proposal",
                """{"type":"object","properties":{},"required":[],"additionalProperties":false}""",
                """{"type":"object","properties":{},"required":[],"additionalProperties":false}""",
                new([], []), new(1024, 1024, 1, 5)),
        ];
        public Task<ArquitecturaBase.Domain.Results.Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public ArquitecturaBase.Domain.Results.Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference reference, string outputJson) =>
            throw new NotSupportedException();
    }
}
