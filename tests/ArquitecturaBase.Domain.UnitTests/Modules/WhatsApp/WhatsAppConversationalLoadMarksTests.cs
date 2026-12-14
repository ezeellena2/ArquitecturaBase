using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Domain.UnitTests.Modules.WhatsApp;

/// <summary>AB-367: what a message keeps of a load, for the operator's chat (CC8-A).</summary>
public sealed class WhatsAppConversationalLoadMarksTests
{
    private static readonly DateTime Now = new(2026, 12, 14, 15, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Contact = Guid.Parse("0193a5c2-0000-7000-8000-000000000010");
    private static readonly Guid Receipt = Guid.Parse("0193a5c2-0000-7000-8000-000000000011");

    [Fact]
    public void Only_what_is_sent_carries_values()
    {
        var sent = WhatsAppMessage.Outbound(Contact, "wamid.out", WhatsAppMessageKind.Text, "Resumen", Now);
        var received = Tap();

        sent.CarryLoadValues();
        received.CarryLoadValues();

        Assert.True(sent.CarriesLoadValues);
        Assert.False(received.CarriesLoadValues);
    }

    [Fact]
    public void Only_a_tap_keeps_what_was_done_with_it()
    {
        var sent = WhatsAppMessage.Outbound(Contact, "wamid.out", WhatsAppMessageKind.Text, "Resumen", Now);

        sent.RecordLoadTap(WhatsAppLoadTapOutcome.Applied, Now);
        sent.RecordLoadSaved(Receipt);

        Assert.Null(sent.LoadTapOutcome);
        Assert.Null(sent.LoadTapSummaryAtUtc);
        Assert.Null(sent.LoadTapReceiptId);
    }

    [Fact]
    public void The_tap_that_saved_the_response_keeps_its_receipt_and_the_summary_it_was_of()
    {
        var tap = Tap();

        tap.RecordLoadTap(WhatsAppLoadTapOutcome.Applied, Now.AddMinutes(-2));
        tap.RecordLoadSaved(Receipt);

        Assert.Equal(WhatsAppLoadTapOutcome.Saved, tap.LoadTapOutcome);
        Assert.Equal(Now.AddMinutes(-2), tap.LoadTapSummaryAtUtc);
        Assert.Equal(Receipt, tap.LoadTapReceiptId);
    }

    [Fact]
    public void Only_a_pending_text_of_the_assistant_carries_values()
    {
        var assistant = WhatsAppOutgoingMessage.CreateAssistantText(Guid.NewGuid(), Contact, Guid.NewGuid(), "Resumen", Now, 1, "5491100000000", 1);
        var manual = WhatsAppOutgoingMessage.Create(Guid.NewGuid(), Contact, Guid.NewGuid(), "Hola", Now);

        assistant.CarryLoadValues();
        manual.CarryLoadValues();

        Assert.True(assistant.CarriesLoadValues);
        Assert.False(manual.CarriesLoadValues);
    }

    private static WhatsAppMessage Tap() =>
        WhatsAppMessage.Inbound(Contact, "wamid.tap", WhatsAppMessageKind.Text, "Confirmar", "LOAD_CONFIRM:1", Now);
}
