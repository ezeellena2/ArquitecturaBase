namespace ArquitecturaBase.Domain.Modules.WhatsApp;

/// <summary>What was done with a tap on a load's summary, kept when it was resolved (CC-D9).</summary>
public enum WhatsAppLoadTapOutcome
{
    /// <summary>A person had the conversation: it was only marked.</summary>
    Paused,

    /// <summary>It acted on the load, or was answered with how the load ended.</summary>
    Applied,

    /// <summary>A button of a summary that was no longer the latest one.</summary>
    Stale,

    /// <summary>It took the receipt the response was saved with.</summary>
    Saved,
}

// AB-338: what the operator's chat reads of a load in a message: a summary that carries values of the form, and a tap on its buttons.
public sealed partial class WhatsAppMessage
{
    /// <summary>Its body may say what was read into a form: the chat shows it only with formrecords.read.</summary>
    public bool CarriesLoadValues { get; private set; }

    public WhatsAppLoadTapOutcome? LoadTapOutcome { get; private set; }

    /// <summary>When the summary of the tapped button was shown, while the load still kept that revision.</summary>
    public DateTime? LoadTapSummaryAtUtc { get; private set; }

    /// <summary>The receipt of the response the tap saved.</summary>
    public Guid? LoadTapReceiptId { get; private set; }

    /// <summary>Only an outbound message: what the assistant sent for a load.</summary>
    public void CarryLoadValues()
    {
        if (Direction == WhatsAppMessageDirection.Outbound) CarriesLoadValues = true;
    }

    /// <summary>Only an inbound tap. The last resolution stands, so a confirmation that saved replaces nothing earlier.</summary>
    public void RecordLoadTap(WhatsAppLoadTapOutcome outcome, DateTime? summaryAtUtc)
    {
        if (Direction != WhatsAppMessageDirection.Inbound) return;
        LoadTapOutcome = outcome;
        LoadTapSummaryAtUtc = summaryAtUtc;
    }

    /// <summary>The tap that took the receipt, once the owner saved it.</summary>
    public void RecordLoadSaved(Guid receiptId)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(receiptId, Guid.Empty);
        if (Direction != WhatsAppMessageDirection.Inbound) return;
        LoadTapOutcome = WhatsAppLoadTapOutcome.Saved;
        LoadTapReceiptId = receiptId;
    }
}
