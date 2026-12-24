using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// I4 (AB-352): this version reads whatsapp.agent@2, whatsapp.reply@2 and whatsapp.draft-reply@2 and offers none. What each channel offers, and every
/// word the model reads of it, is what it was before; the next deployment offers the new ones and changes these values on purpose.
/// </summary>
public sealed class WhatsAppAssistantOfferTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private const string Automatic = "forms.propose-registration@1 forms.clarify-registration@1 whatsapp.decline-form@1 forms.missing-request.propose@1 "
        + "forms.catalog-filters.metadata@1 forms.catalog-filters.propose@1 forms.authoring.forms@1 forms.authoring.catalogs@1 forms.authoring.propose-form@2 "
        + "forms.authoring.propose-catalog@2 forms.authoring.propose-import@1 forms.authoring.decline@1 whatsapp.reply@1 whatsapp.draft-reply@1 whatsapp.agent-knowledge@1";

    [Theory]
    [InlineData("automatic", Automatic, "assistant_proposal@2")]
    [InlineData("manual", "forms.propose-registration@1 forms.clarify-registration@1 whatsapp.decline-form@1 forms.missing-request.propose@1 "
        + "whatsapp.reply@1 whatsapp.draft-reply@1 whatsapp.agent-knowledge@1", "assistant_proposal@1")]
    [InlineData("test", "whatsapp.agent-knowledge@1 forms.propose-registration@1 forms.clarify-registration@1 whatsapp.reply@1 whatsapp.draft-reply@1",
        "assistant_proposal@2")]
    public async Task Each_channel_offers_the_versions_it_offered_before(string channel, string offered, string terminal)
    {
        var fixture = new WhatsAppAssistantContextFixture();
        fixture.Agents.Agent = new(1, "es", new("Asistente", "", "", "", "", new("Te paso con una persona.", null)), [],
            WhatsAppAssistantAgentLimits.DefaultLimits);
        if (channel == "automatic") fixture.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);

        var context = channel == "test" ? (await TestPolicy(fixture).ContextAsync(fixture.Operator.Id, fixture.Contact.Id, Ct)).Value
            : (await fixture.Policy.CaptureAsync(fixture.Contact, channel == "manual" ? fixture.Operator.Id : null, Ct)).Value.Context;

        Assert.Equal(offered, string.Join(' ', context.AllowedCapabilities.Select(item => $"{item.Id}@{item.Version}")));
        Assert.Equal("whatsapp.agent@1 forms.assistant-candidates@1 whatsapp.agent-history@1",
            string.Join(' ', context.PreloadedCapabilities!.Select(item => $"{item.Id}@{item.Version}")));
        Assert.Equal(terminal, string.Join(' ', context.AllowedTerminals.Select(item => $"{item.Id}@{item.Version}")));
    }

    // The whole definition: description, schemas, budget and what decides who gets it.
    [Theory]
    [InlineData(WhatsAppAssistantAgentCapabilitySource.AgentId, "61E29AAD7E5C02F1")]
    [InlineData(WhatsAppAssistantAgentCapabilitySource.KnowledgeId, "D9315BE3FED5FD76")]
    [InlineData(WhatsAppAssistantAgentCapabilitySource.HistoryId, "A85E5F2EB99F1987")]
    [InlineData(WhatsAppAssistantAgentCapabilitySource.ReplyId, "B030EAC402AC002D")]
    [InlineData(WhatsAppAssistantAgentCapabilitySource.DraftId, "F9739F7EB2CF27C0")]
    public void What_the_model_reads_of_each_offered_capability_did_not_change(string id, string fingerprint)
    {
        // Taken from commit 694d0c6a0, before the new versions were registered.
        Assert.Equal(fingerprint, Fingerprint(id, 1));
    }

    // While both deployments live together, each copy tells the model its own text of the version a turn sealed: a change here has to
    // work next to the copies that still have the other text.
    [Theory]
    [InlineData(WhatsAppAssistantAgentCapabilitySource.AgentId, "1ADDAFDC8C7C6323")]
    [InlineData(WhatsAppAssistantAgentCapabilitySource.ReplyId, "D47E7233AA577C14")]
    [InlineData(WhatsAppAssistantAgentCapabilitySource.DraftId, "17F44A3348C158DD")]
    public void What_the_model_reads_of_each_second_version_changes_only_on_purpose(string id, string fingerprint) =>
        Assert.Equal(fingerprint, Fingerprint(id, 2));

    private static string Fingerprint(string id, int version)
    {
        var definition = Assert.Single(new WhatsAppAssistantAgentCapabilitySource(null!, null!, null!, null!, null!).Definitions,
            item => item.Id == id && item.Version == version);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(definition, JsonSerializerOptions.Web))))[..16];
    }

    private static WhatsAppAssistantAgentTestPolicy TestPolicy(WhatsAppAssistantContextFixture fixture) => new(fixture.Recipients, fixture.Settings,
        new FakeAssistantForms(), new WhatsAppAssistantPresentationFixture.RecordSource(), fixture.Capabilities, new UnavailableSupportRequestChannel(),
        fixture.CannotHelp());
}
