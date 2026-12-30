using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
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

        Assert.Equal((spreadsheet, document, conversation), (WhatsAppAssistantAccessPolicy.LoadsSpreadsheetOnly(context),
            WhatsAppAssistantAccessPolicy.LoadsDocumentOnly(context), WhatsAppAssistantAccessPolicy.LoadsConversation(context)));
    }
}
