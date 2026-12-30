using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.TestSupport;
using Turn = ArquitecturaBase.Application.Models.Assistant.AssistantConversationTurn;

namespace ArquitecturaBase.ArchitectureTests.Modules.BusinessForms;

public sealed class FormContinuationTests
{
    [Fact]
    public void Continuation_references_match_the_owners_active_declarations()
    {
        var definitions = ModuleApplicationRegistration.CapabilityDefinitions();
        Assert.Equal(StructuredContinuation.Document, Offered(Turn.DocumentAlone));
        Assert.Equal(StructuredContinuation.Spreadsheet, Offered(Turn.SpreadsheetAlone));
        Assert.Equal(StructuredContinuation.Spreadsheet, Offered(Turn.SpreadsheetWithRequest).TakeLast(2));
        Assert.Equal(StructuredContinuation.Suggestions, Offered(Turn.AfterCapture).TakeLast(2));

        IEnumerable<AssistantCapabilityReference> Offered(Turn turn) =>
            from definition in definitions
            from offer in definition.Conversation
            where offer.Turn == turn
            orderby offer.Place
            select new AssistantCapabilityReference(definition.Id, definition.Version);
    }
}
