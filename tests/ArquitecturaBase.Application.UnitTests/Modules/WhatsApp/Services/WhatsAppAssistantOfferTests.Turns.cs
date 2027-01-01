using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed partial class WhatsAppAssistantOfferTests
{
    // What WhatsApp asks for, before the engine filters the tools. These are literal ordered lists, independent of the catalog.
    private const string Manual = "forms.assistant-candidates@1 forms.propose-registration@1 forms.clarify-registration@1 "
        + "whatsapp.offered-forms@1 whatsapp.no-reply@1 whatsapp.decline-form@1 forms.missing-request.propose@1";
    private const string Authoring = " forms.catalog-filters.metadata@1 forms.catalog-filters.propose@1 forms.authoring.forms@1 "
        + "forms.authoring.catalogs@1 forms.authoring.propose-form@2 forms.authoring.propose-catalog@2 forms.authoring.propose-import@1 forms.authoring.decline@1";
    private const string WithoutAgent = Manual + Authoring;
    private const string BasicReplies = "whatsapp.offered-forms@1 whatsapp.no-reply@1 whatsapp.decline-form@1";
    private const string Replies = "whatsapp.reply@2 whatsapp.draft-reply@2 whatsapp.agent-knowledge@1";
    private const string AgentWithoutForms = "whatsapp.decline-form@1 " + Replies;
    private const string Preloads = "whatsapp.agent@2 forms.assistant-candidates@1 whatsapp.agent-history@1";
    private const string AgentAndHistory = "whatsapp.agent@2 whatsapp.agent-history@1";
    private const string Support = " support.propose-request@1";
    private const string Query = " business_query@1";
    private const string Document = "forms.documents.candidates@1 forms.documents.propose-entry@1";
    private const string Rows = "forms.documents.candidates@1 forms.documents.propose-rows@1";

    [Theory]
    [InlineData(true,  false, false, false, WithoutAgent, null, 1)]
    [InlineData(false, false, false, false, BasicReplies, null, 1)]
    [InlineData(true,  false, false, true,  WithoutAgent, null, 1)]
    [InlineData(false, false, false, true,  BasicReplies, null, 1)]
    [InlineData(true,  false, true,  false, WithoutAgent + Support, null, 1)]
    [InlineData(false, false, true,  false, BasicReplies + Support, null, 1)]
    [InlineData(true,  false, true,  true,  WithoutAgent + Support, null, 1)]
    [InlineData(false, false, true,  true,  BasicReplies + Support, null, 1)]
    [InlineData(true,  true,  false, false, Automatic, Preloads, 2)]
    [InlineData(false, true,  false, false, AgentWithoutForms, AgentAndHistory, 2)]
    [InlineData(true,  true,  true,  false, Automatic + Support, Preloads, 2)]
    [InlineData(false, true,  true,  false, AgentWithoutForms + Support, AgentAndHistory, 2)]
    [InlineData(true,  true,  false, true,  Automatic + Query, Preloads, 2)]
    [InlineData(false, true,  false, true,  AgentWithoutForms + Query, AgentAndHistory, 2)]
    [InlineData(true,  true,  true,  true,  Automatic + Support + Query, Preloads, 2)]
    [InlineData(false, true,  true,  true,  AgentWithoutForms + Support + Query, AgentAndHistory, 2)]
    public async Task The_automatic_offer_depends_on_the_agent_support_and_read_permission(bool forms, bool agent, bool support,
        bool read, string offered, string? preloaded, int terminal)
    {
        var host = Turn(forms, agent, support, read);
        AssertOffer(await MessageAsync(host, host.Reader.Source!), offered, preloaded, terminal);
    }

    [Fact]
    public async Task Turning_off_drafting_keeps_the_other_tools_without_looking_up_personal_sources()
    {
        var host = Turn(forms: true);
        var agent = host.Context.Agents.Agent!;
        var source = Assert.Single(host.Context.Sources.OfType<FakePersonalReadSource>());
        host.Context.Agents.Agent = agent with
        {
            Limits = agent.Limits with { AllowedActions = [.. agent.Limits.AllowedActions.Except([WhatsAppAssistantActionKind.DraftedReply])] }
        };

        AssertOffer(await MessageAsync(host, host.Reader.Source!), Automatic + Support, Preloads, 2);
        Assert.Equal(0, source.SourceLookups);

        host.Context.Agents.Agent = agent;
        AssertOffer(await MessageAsync(host, host.Reader.Source!), Automatic + Support + Query, Preloads, 2);
        Assert.Equal(1, source.SourceLookups);
    }

    [Theory]
    [InlineData(true, Automatic, Preloads)]
    [InlineData(false, AgentWithoutForms, AgentAndHistory)]
    public async Task Read_permission_without_a_verified_source_adds_nothing(bool forms, string offered, string preloaded)
    {
        var host = Turn(forms, support: false, verified: false);
        AssertOffer(await MessageAsync(host, host.Reader.Source!), offered, preloaded, 2);
    }

    [Theory]
    [InlineData(true, false, Manual, null)]
    [InlineData(false, false, BasicReplies, null)]
    [InlineData(true, true, "forms.propose-registration@1 forms.clarify-registration@1 whatsapp.decline-form@1 forms.missing-request.propose@1 " + Replies, Preloads)]
    [InlineData(false, true, AgentWithoutForms, AgentAndHistory)]
    public async Task An_operator_gets_one_suggestion_without_authoring_support_or_queries(bool forms, bool agent, string offered, string? preloaded)
    {
        var h = Turn(forms, agent).Context;
        var result = await h.Policy.CaptureAsync(h.Contact, h.Operator.Id, Ct);
        AssertOffer(result.Value.Context, offered, preloaded, 1);
    }

    private const string TestOffer = "whatsapp.agent-knowledge@1 forms.propose-registration@1 forms.clarify-registration@1 whatsapp.reply@2 whatsapp.draft-reply@2";
    private const string TestWithoutForms = "whatsapp.agent-knowledge@1 whatsapp.reply@2 whatsapp.draft-reply@2";

    [Theory]
    [InlineData(true, false, TestOffer, Preloads)]
    [InlineData(false, false, TestWithoutForms, AgentAndHistory)]
    [InlineData(true, true, TestOffer + Support, Preloads)]
    [InlineData(false, true, TestWithoutForms + Support, AgentAndHistory)]
    public async Task Testing_the_saved_agent_has_its_own_order_and_never_offers_queries(bool forms, bool support, string offered, string preloaded)
    {
        var h = Turn(forms, support: support).Context;
        var result = await TestPolicy(h).ContextAsync(h.Operator.Id, h.Contact.Id, Ct);
        AssertOffer(result.Value, offered, preloaded, 2);
    }

    [Theory]
    [InlineData(true, false, false, WithoutAgent + " " + Document, null, 1)]
    [InlineData(false, false, false, BasicReplies, null, 1)]
    [InlineData(true, true, false, Automatic + " " + Document, Preloads, 2)]
    [InlineData(false, true, false, AgentWithoutForms, AgentAndHistory, 2)]
    [InlineData(true, false, true, WithoutAgent + Support + " " + Document, null, 1)]
    [InlineData(false, false, true, BasicReplies + Support, null, 1)]
    [InlineData(true, true, true, Automatic + Support + " " + Document, Preloads, 2)]
    [InlineData(false, true, true, AgentWithoutForms + Support, AgentAndHistory, 2)]
    public async Task A_document_with_a_request_keeps_support_but_drops_the_query(bool forms, bool agent, bool support,
        string offered, string? preloaded, int terminal)
    {
        var host = Turn(forms, agent, support);
        AssertOffer(await MessageAsync(host, FileSource(host, "pdf", alone: false)), offered, preloaded, terminal);
    }

    // The declared capabilities and the permission to load are independent inputs to the turn policy.
    // Without the forms owner a new upload cannot grant that permission. Exercise the calculated lists either way.
    [Theory]
    [InlineData(true, "pdf", true, true, Document)]
    [InlineData(false, "pdf", true, true, "")]
    [InlineData(true, "jpg", true, true, Document + Support)]
    [InlineData(false, "jpg", true, true, "support.propose-request@1")]
    [InlineData(true, "jpg", true, false, "whatsapp.no-reply@1 support.propose-request@1")]
    [InlineData(false, "jpg", true, false, "whatsapp.no-reply@1 support.propose-request@1")]
    [InlineData(true, "jpg", false, true, Document)]
    [InlineData(false, "jpg", false, true, "")]
    [InlineData(true, "jpg", false, false, Document)]
    [InlineData(false, "jpg", false, false, "")]
    public async Task Only_a_standalone_photo_can_also_offer_support(bool forms, string extension, bool support, bool canLoad, string offered)
    {
        var host = Turn(forms, support: support);
        AssertOffer(await MessageAsync(host, FileSource(host, extension, alone: true), canLoad: canLoad), offered);
    }

    // A previously prepared file can carry rows even when the installation no longer declares any forms capabilities.
    [Theory]
    [InlineData(true, false, BasicReplies + " forms.missing-request.propose@1" + Authoring + " " + Rows, null, 1)]
    [InlineData(false, false, BasicReplies + " " + Rows, null, 1)]
    [InlineData(true, true, "whatsapp.decline-form@1 forms.missing-request.propose@1" + Authoring + " " + Replies + " " + Rows, AgentAndHistory, 2)]
    [InlineData(false, true, AgentWithoutForms + " " + Rows, AgentAndHistory, 2)]
    public async Task A_spreadsheet_with_a_request_replaces_text_registration_with_rows(bool forms, bool agent, string offered, string? preloaded, int terminal)
    {
        var host = Turn(forms, agent);
        AssertOffer(await MessageAsync(host, FileSource(host, "csv", alone: false)), offered, preloaded, terminal);
    }

    [Theory]
    [InlineData(true, false, false, WithoutAgent, null, 1)]
    [InlineData(false, false, false, BasicReplies, null, 1)]
    [InlineData(true, true, false, Automatic, Preloads, 2)]
    [InlineData(false, true, false, AgentWithoutForms, AgentAndHistory, 2)]
    [InlineData(true, false, true, WithoutAgent, null, 1)]
    [InlineData(false, false, true, BasicReplies, null, 1)]
    [InlineData(true, true, true, Automatic, Preloads, 2)]
    [InlineData(false, true, true, AgentWithoutForms, AgentAndHistory, 2)]
    public async Task A_spreadsheet_in_the_conversation_excludes_support_and_queries(bool forms, bool agent, bool inherited,
        string offered, string? preloaded, int terminal)
    {
        var host = Turn(forms, agent);
        var source = inherited ? host.Reader.Source! : FileSource(host, "csv", alone: false, rows: false);
        AssertOffer(await MessageAsync(host, source, inherited: inherited), offered, preloaded, terminal);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task A_spreadsheet_alone_only_offers_to_load_rows(bool forms, bool agent)
    {
        var host = Turn(forms, agent);
        AssertOffer(await MessageAsync(host, FileSource(host, "csv", alone: true)), Rows);
    }

    [Theory]
    [InlineData(true, "pdf", Document)]
    [InlineData(false, "pdf", Document)]
    [InlineData(true, "jpg", Document)]
    [InlineData(false, "jpg", Document)]
    [InlineData(true, "csv", Rows)]
    [InlineData(false, "csv", Rows)]
    public async Task Choosing_a_form_from_the_list_keeps_only_the_load_even_for_a_photo(bool forms, string extension, string offered)
    {
        var host = Turn(forms);
        var source = FileSource(host, extension, alone: extension == "jpg");
        var original = await MessageAsync(host, source);
        var chosen = Guid.NewGuid();

        var focused = host.Context.Capabilities.Focused(original, chosen, source.Spreadsheet is not null);

        Assert.Equal(chosen, focused.FocusDefinitionId);
        AssertOffer(focused, offered);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task An_active_load_has_only_its_own_read_and_proposal(bool forms, bool agent)
    {
        var host = Turn(forms, agent);
        AssertOffer(await MessageAsync(host, host.Reader.Source!, loading: true), "whatsapp.form-load.propose@1", "whatsapp.form-load@1");
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, false, false)]
    public async Task A_captured_record_has_its_own_suggestions(bool forms, bool agent, bool automatic)
    {
        var h = Turn(forms, agent).Context;
        await AssertCaptureAsync(h, forms, automatic);
    }

    private static async Task AssertCaptureAsync(WhatsAppAssistantContextFixture h, bool forms, bool automatic)
    {
        if (automatic) h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var captured = await h.Policy.CaptureAsync(h.Contact, automatic ? null : h.Operator.Id, Ct);
        var record = Guid.NewGuid();

        var suggestion = h.Capabilities.ForCapturedRecord(captured.Value.Context, record);

        Assert.Equal(record, suggestion.SourceRecordId);
        AssertOffer(suggestion, BasicReplies + " forms.suggestion-candidates@1 forms.propose-suggestion@1");
        Assert.Equal(forms, h.Capabilities.HasRole(suggestion, AssistantCapabilityRole.Suggestion));
    }

    private static void AssertOffer(AssistantChannelContext context, string offered, string? preloaded = null, int terminal = 1)
    {
        Assert.Equal(offered.Split(' ', StringSplitOptions.RemoveEmptyEntries), context.AllowedCapabilities.Select(item => $"{item.Id}@{item.Version}"));
        Assert.Equal(preloaded?.Split(' '), context.PreloadedCapabilities?.Select(item => $"{item.Id}@{item.Version}"));
        Assert.Equal(new[] { new AssistantTerminalReference("assistant_proposal", terminal) }, context.AllowedTerminals);
    }

    private static WhatsAppAssistantSuggestionFixture Turn(bool forms, bool agent = true, bool support = true, bool read = true, bool verified = true)
    {
        var host = Conversation(agent, support);
        var h = host.Context;
        if (!forms) h.Sources.Remove(FakeInstalledAssistantCapabilities.Forms);
        if (!support) h.Sources.Remove(FakeInstalledAssistantCapabilities.Support);
        h.Sources.Add(new FakePersonalReadSource { SourceCodes = verified ? ["test"] : [] });
        if (read) h.Permissions.Permissions[h.Subject.Id] = ["reports.read"];
        return host;
    }

    private static WhatsAppAssistantSuggestionFixture Conversation(bool agent, bool support)
    {
        var host = new WhatsAppAssistantSuggestionFixture();
        var h = host.Context;
        if (agent) h.Agents.Agent = new(1, "es", new("Asistente", "", "", "", "", new("Te paso con una persona.", null)), [],
            WhatsAppAssistantAgentLimits.DefaultLimits);
        h.Support.Installed = support;
        if (support) h.Support.Requesters.Add(h.Subject.Id);
        return host;
    }

    private static async Task<AssistantChannelContext> MessageAsync(WhatsAppAssistantSuggestionFixture host, WhatsAppAssistantSourceRow source,
        bool canLoad = true, bool inherited = false, bool loading = false)
    {
        var contact = host.Context.Contact;
        contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var terminals = new WhatsAppAssistantTerminalFixture();
        if (inherited) terminals.Reader.Reference = terminals.Reference with { ContactId = contact.Id, AttachmentMessageId = Guid.NewGuid() };
        var documents = new WhatsAppAssistantDocumentTests.Documents(host.UnitOfWork) { Loading = new(true, canLoad) };
        var policy = new WhatsAppAssistantTurnContextPolicy(host.Context.Policy, terminals.Policy,
            WhatsAppAssistantAcceptanceFixture.CreateDocuments(host, documents), host.Context.Capabilities);
        var previous = terminals.Reader.Reference?.RequestId;
        var captured = await policy.CaptureAsync(contact, source, previous, Ct);
        Assert.NotNull(captured);
        return await policy.ForMessageAsync(contact, captured, source, previous, loading, Ct);
    }

    private static WhatsAppAssistantSourceRow FileSource(WhatsAppAssistantSuggestionFixture host, string extension, bool alone, bool rows = true)
    {
        var source = host.Reader.Source! with
        {
            Body = alone ? "" : "Cargalo",
            State = alone ? WhatsAppAssistantSourceState.Alone : WhatsAppAssistantSourceState.Ready,
        };
        var key = $"whatsapp/documents/{source.Id:N}.{extension}";
        var name = $"archivo.{extension}";
        var hash = new string('a', 64);
        if (extension == "csv")
        {
            var sheet = new StructuredSpreadsheet(name, StructuredSpreadsheetKind.Csv, "text/csv", 12, hash, "", 2, 1,
                [new(1, new Dictionary<string, string> { ["A"] = "Texto" })]) { DataRowCount = rows ? 1 : null };
            return source with
            {
                Kind = WhatsAppMessageKind.Spreadsheet,
                Spreadsheet = new(source.Id, key, name, 12, hash, source.ContentExpiresAtUtc, JsonSerializer.Serialize(sheet, JsonSerializerOptions.Web)),
            };
        }
        var reading = new StructuredDocumentReading(StructuredDocumentReadability.Readable, null, "es", "Texto", false);
        return source with
        {
            Kind = WhatsAppMessageKind.ReceivedDocument,
            Document = new(source.Id, key, name, 12, hash, extension == "pdf" ? 1 : null, source.ContentExpiresAtUtc,
                WhatsAppReceivedDocumentReadingPolicy.SerializeReading(reading)),
        };
    }
}
