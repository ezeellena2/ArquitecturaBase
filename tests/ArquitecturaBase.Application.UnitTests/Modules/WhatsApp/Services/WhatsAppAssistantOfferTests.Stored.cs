using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed partial class WhatsAppAssistantOfferTests
{
    // Synthetic ContextJson as stored before the catalog change. Never regenerate these from the current offer.
    private const string StoredSpreadsheet = """
        {
          "channelId":"whatsapp-assistant","actorUserId":"018f0000-0000-7000-8000-000000000001",
          "subjectUserId":"018f0000-0000-7000-8000-000000000001","culture":"es","timeZoneId":"UTC",
          "requiredPermissions":{"actor":[],"subject":[]},
          "allowedCapabilities":[{"id":"forms.documents.candidates","version":1},{"id":"forms.documents.propose-rows","version":1}],
          "allowedTerminals":[{"id":"assistant_proposal","version":1}],"interactionMode":1
        }
        """;

    private const string StoredDocument = """
        {
          "channelId":"whatsapp-assistant","actorUserId":"018f0000-0000-7000-8000-000000000001",
          "subjectUserId":"018f0000-0000-7000-8000-000000000001","culture":"es","timeZoneId":"UTC",
          "requiredPermissions":{"actor":[],"subject":[]},
          "allowedCapabilities":[{"id":"forms.documents.candidates","version":1},{"id":"forms.documents.propose-entry","version":1}],
          "allowedTerminals":[{"id":"assistant_proposal","version":1}],"interactionMode":1
        }
        """;

    private const string StoredPhotoWithSupport = """
        {
          "channelId":"whatsapp-assistant","actorUserId":"018f0000-0000-7000-8000-000000000001",
          "subjectUserId":"018f0000-0000-7000-8000-000000000001","culture":"es","timeZoneId":"UTC",
          "requiredPermissions":{"actor":[],"subject":[]},
          "allowedCapabilities":[{"id":"forms.documents.candidates","version":1},{"id":"forms.documents.propose-entry","version":1},
                                 {"id":"support.propose-request","version":1}],
          "allowedTerminals":[{"id":"assistant_proposal","version":1}],"interactionMode":1
        }
        """;

    private const string StoredLoad = """
        {
          "channelId":"whatsapp-assistant","actorUserId":"018f0000-0000-7000-8000-000000000001",
          "subjectUserId":"018f0000-0000-7000-8000-000000000001","culture":"es","timeZoneId":"UTC",
          "requiredPermissions":{"actor":[],"subject":[]},
          "allowedCapabilities":[{"id":"whatsapp.form-load.propose","version":1}],
          "allowedTerminals":[{"id":"assistant_proposal","version":1}],"interactionMode":1,
          "preloadedCapabilities":[{"id":"whatsapp.form-load","version":1}]
        }
        """;

    [Theory]
    [InlineData(StoredSpreadsheet)]
    [InlineData(StoredDocument)]
    [InlineData(StoredPhotoWithSupport)]
    public void Opaque_continuation_references_do_not_supply_roles_without_their_owner(string json)
    {
        var context = JsonSerializer.Deserialize<AssistantChannelContext>(json, JsonSerializerOptions.Web)!;
        var capabilities = new WhatsAppAssistantContextFixture(withForms: false).Capabilities;
        Assert.False(capabilities.LoadsSpreadsheetOnly(context));
        Assert.False(capabilities.LoadsDocumentOnly(context));
    }

    [Fact]
    public void A_file_only_context_needs_the_exact_installed_versions_and_both_distinct_spreadsheet_roles()
    {
        var capabilities = new WhatsAppAssistantContextFixture().Capabilities;
        var document = JsonSerializer.Deserialize<AssistantChannelContext>(StoredDocument, JsonSerializerOptions.Web)!;
        var candidates = document.AllowedCapabilities[0];
        var entry = document.AllowedCapabilities[1];
        Assert.False(capabilities.LoadsDocumentOnly(document with { AllowedCapabilities = [entry, new("unknown.request", 1)] }));
        Assert.True(capabilities.LoadsDocumentOnly(document with { AllowedCapabilities = [entry, new("support.propose-request", 2)] }));
        Assert.False(capabilities.LoadsDocumentOnly(document with { AllowedCapabilities = [entry, new("support.propose-request", 3)] }));
        Assert.False(capabilities.LoadsDocumentOnly(document with { AllowedCapabilities = [candidates, entry with { Version = 2 }] }));
        Assert.False(capabilities.LoadsSpreadsheetOnly(document with { AllowedCapabilities = [candidates, candidates] }));
    }

    [Theory]
    [InlineData(StoredSpreadsheet, true, false, false)]
    [InlineData(StoredDocument, false, true, false)]
    [InlineData(StoredPhotoWithSupport, false, true, false)]
    [InlineData(StoredLoad, false, false, true)]
    public void A_stored_context_still_identifies_its_kind_of_load(string json, bool spreadsheet, bool document, bool conversation)
    {
        var subject = Guid.Parse("018f0000-0000-7000-8000-000000000001");
        var reference = new WhatsAppAssistantReferenceRow(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), subject, subject,
            WhatsAppAssistantRequestKind.Automatic, 1, 1, json, DateTime.UnixEpoch.AddDays(1), WhatsAppAssistantRequestState.Pending, null, null, null);

        var context = WhatsAppAssistantSuggestionPolicy.Context(reference);
        var capabilities = new WhatsAppAssistantContextFixture().Capabilities;

        Assert.Equal((spreadsheet, document, conversation), (capabilities.LoadsSpreadsheetOnly(context),
            capabilities.LoadsDocumentOnly(context), WhatsAppAssistantAccessPolicy.LoadsConversation(context)));
    }
}
