namespace ArquitecturaBase.Domain.Modules.WhatsApp;

// AB-338: a text of a load that says what was read into its form, such as its summary.
public sealed partial class WhatsAppOutgoingMessage
{
    /// <summary>Its body may say what was read into a form: the chat shows it only with formrecords.read.</summary>
    public bool CarriesLoadValues { get; private set; }

    /// <summary>Only a pending message of the assistant.</summary>
    public void CarryLoadValues()
    {
        if (Origin == WhatsAppMessageOrigin.Assistant && State == WhatsAppOutgoingMessageState.Pending) CarriesLoadValues = true;
    }
}
