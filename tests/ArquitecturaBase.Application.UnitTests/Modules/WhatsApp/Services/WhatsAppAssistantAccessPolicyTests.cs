using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Turn = ArquitecturaBase.Application.Models.Assistant.AssistantConversationTurn;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

public sealed class WhatsAppAssistantAccessPolicyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    [Fact]
    public async Task A_real_operator_needs_only_chat_read_and_send_without_a_Home_permission()
    { var h=new WhatsAppAssistantContextFixture();var result=await h.Policy.RequireOperatorAsync(Ct);Assert.True(result.IsSuccess);Assert.Equal(h.Operator.Id,result.Value.Id); }
    [Fact]
    public async Task A_manual_suggestion_has_no_actor_before_a_signed_in_operator_requests_it()
    { var h=new WhatsAppAssistantContextFixture();h.Current.UserId=null;var result=await h.Policy.RequireOperatorAsync(Ct);Assert.Equal(ErrorType.Unauthorized,result.Error.Type); }
    [Theory]
    [InlineData(WhatsAppPermissions.Read)]
    [InlineData(WhatsAppPermissions.Send)]
    public async Task A_partial_operator_permission_does_not_authorize_a_suggestion(string only)
    { var h=new WhatsAppAssistantContextFixture();h.Permissions.Permissions[h.Operator.Id]=[only];Assert.Equal(ErrorType.Forbidden,(await h.Policy.RequireOperatorAsync(Ct)).Error.Type); }

    [Fact]
    public async Task A_suggestion_is_not_captured_for_another_operator()
    {
        var h = new WhatsAppAssistantContextFixture();
        var other = h.Users.AddUser("other-operator@example.test");
        h.Permissions.Permissions[other.Id] = [WhatsAppPermissions.Read];

        var captured = await h.Policy.CaptureAsync(h.Contact, other.Id, Ct);

        Assert.Equal(WhatsAppAssistantErrors.Forbidden, captured.Error);
    }

    [Fact]
    public async Task Automatic_context_uses_the_recipient_and_the_business_zone_without_inheriting_operator_permissions()
    {
        var h=new WhatsAppAssistantContextFixture();h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var result=await h.Policy.CaptureAsync(h.Contact,null,Ct);Assert.True(result.IsSuccess);var context=result.Value.Context;
        Assert.Equal(h.Subject.Id,context.ActorUserId);Assert.Equal(h.Subject.Id,context.SubjectUserId);
        Assert.Equal("America/New_York",context.TimeZoneId);Assert.NotEqual(h.Subject.TimeZoneId,context.TimeZoneId);
        Assert.Empty(context.RequiredPermissions.Actor);Assert.Empty(context.RequiredPermissions.Subject);
        Assert.Equal("whatsapp-assistant",context.ChannelId);Assert.Equal(AssistantInteractionMode.Assistant,context.InteractionMode);
    }
    [Fact]
    public async Task Manual_context_keeps_the_operator_and_subject_separate_without_globally_requiring_form_creation()
    {
        var h=new WhatsAppAssistantContextFixture();var result=await h.Policy.CaptureAsync(h.Contact,h.Operator.Id,Ct);Assert.True(result.IsSuccess);var context=result.Value.Context;
        Assert.Equal(h.Operator.Id,context.ActorUserId);Assert.Equal(h.Subject.Id,context.SubjectUserId);
        Assert.Equal(new[]{WhatsAppPermissions.Read,WhatsAppPermissions.Send},context.RequiredPermissions.Actor);Assert.Empty(context.RequiredPermissions.Subject);
        Assert.Equal("whatsapp-manual",context.ChannelId);Assert.Equal(AssistantInteractionMode.Manual,context.InteractionMode);
        Assert.Equal(h.Contact.Id,context.ChannelConversationId);
    }
    [Theory]
    [InlineData(false,7)]
    [InlineData(true,15)]
    public async Task Only_the_automatic_channel_offers_catalog_filter_and_authoring_proposals(bool automatic,int count)
    {
        var h=new WhatsAppAssistantContextFixture();if(automatic)h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var captured=await h.Policy.CaptureAsync(h.Contact,automatic?null:h.Operator.Id,Ct);
        Assert.True(captured.IsSuccess);Assert.Equal(count,captured.Value.Context.AllowedCapabilities.Count);
        Assert.Equal(automatic,captured.Value.Context.AllowedCapabilities.Any(capability=>capability.Id=="forms.catalog-filters.metadata"));
        Assert.Equal(automatic,captured.Value.Context.AllowedCapabilities.Any(capability=>capability.Id=="forms.catalog-filters.propose"));
        Assert.Contains(captured.Value.Context.AllowedCapabilities,capability=>capability.Id=="forms.missing-request.propose");
        // IA3-A: the person's own conversation reads, proposes or declines forms and catalogs; each by its own permissions.
        Assert.Equal(automatic?6:0,captured.Value.Context.AllowedCapabilities.Count(capability=>capability.Id.StartsWith("forms.authoring.",StringComparison.Ordinal)));
    }

    // IA, Stage 2: the catalog maps the conversation's spreadsheet (version 2) and an import needs one, which the engine leaves out
    // of a turn without a spreadsheet: 15 definitions with the terminal, or 16 with a spreadsheet, the cap.
    [Fact]
    public async Task The_automatic_channel_offers_the_catalog_with_its_mapping_and_the_import_within_the_sixteen_definitions()
    {
        var h=new WhatsAppAssistantContextFixture();h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var context=(await h.Policy.CaptureAsync(h.Contact,null,Ct)).Value.Context;
        Assert.Contains(new AssistantCapabilityReference("forms.authoring.propose-catalog",2),context.AllowedCapabilities);
        Assert.Contains(new AssistantCapabilityReference("forms.authoring.propose-import",1),context.AllowedCapabilities);
        Assert.DoesNotContain(new AssistantCapabilityReference("forms.authoring.propose-catalog",1),context.AllowedCapabilities);
        // Stage 3: the form also reads the conversation's document (version 2), in place of version 1.
        Assert.Contains(new AssistantCapabilityReference("forms.authoring.propose-form",2),context.AllowedCapabilities);
        Assert.DoesNotContain(new AssistantCapabilityReference("forms.authoring.propose-form",1),context.AllowedCapabilities);
        Assert.Equal(16,context.AllowedCapabilities.Count+context.AllowedTerminals.Count);
        Assert.Equal(context.AllowedCapabilities.Count,context.AllowedCapabilities.Select(capability=>capability.Id).Distinct(StringComparer.Ordinal).Count());
        // Task 9 of the documents: only a turn with a document declares the documents' candidates and proposal.
        Assert.DoesNotContain(context.AllowedCapabilities,StructuredContinuation.Document.Contains);
    }

    // Task 9: a read document with its request keeps the whole conversation, with or without an agent, and adds the documents' two.
    [Theory]
    [InlineData(false,17)]
    [InlineData(true,17)]
    public async Task A_document_with_its_request_adds_the_documents_capabilities_to_the_conversation(bool agent,int declared)
    {
        var h=new WhatsAppAssistantContextFixture();h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        if(agent) h.Agents.Agent=new(1,"es",new("Asistente","","","","",new("Te paso con una persona.",null)),[],
            WhatsAppAssistantAgentLimits.DefaultLimits);
        var captured=(await h.Policy.CaptureAsync(h.Contact,null,Ct)).Value.Context;
        var context=h.Capabilities.ForFile(captured, Turn.DocumentWithRequest);
        Assert.Equal([..captured.AllowedCapabilities,..StructuredContinuation.Document],context.AllowedCapabilities);
        Assert.Equal(declared,context.AllowedCapabilities.Count);
        Assert.Equal((captured.PreloadedCapabilities,captured.AllowedTerminals),(context.PreloadedCapabilities,context.AllowedTerminals));
        Assert.Equal(context.AllowedCapabilities,h.Capabilities.ForFile(context, Turn.DocumentWithRequest).AllowedCapabilities);
    }

    // Task 9 of the documents: a read document without a request only loads it, with or without an agent: the documents' candidates and
    // proposal, no preloads and one proposal; the people and the conversation stay the same.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_document_alone_only_loads_it(bool agent)
    {
        var h=new WhatsAppAssistantContextFixture();h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        if(agent) h.Agents.Agent=new(1,"es",new("Asistente","","","","",new("Te paso con una persona.",null)),[],
            WhatsAppAssistantAgentLimits.DefaultLimits);
        var captured=(await h.Policy.CaptureAsync(h.Contact,null,Ct)).Value.Context;
        var context=h.Capabilities.ForFile(captured, Turn.DocumentAlone);
        Assert.Equal(StructuredContinuation.Document,context.AllowedCapabilities);
        Assert.Equal(new[]{new AssistantTerminalReference("assistant_proposal",1)},context.AllowedTerminals);
        Assert.Null(context.PreloadedCapabilities);
        Assert.Equal((captured.ChannelId,captured.ActorUserId,captured.SubjectUserId,captured.Culture,captured.InteractionMode),
            (context.ChannelId,context.ActorUserId,context.SubjectUserId,context.Culture,context.InteractionMode));
        Assert.True(h.Capabilities.LoadsDocumentOnly(context));
        Assert.False(h.Capabilities.LoadsDocumentOnly(captured));
    }

    [Fact]
    public async Task A_photo_of_a_person_who_cannot_load_offers_support_or_no_reply()
    {
        var h = WithAutomaticAgent();
        h.Support.Installed = true;
        h.Support.Requesters.Add(h.Subject.Id);
        var captured = await h.Policy.CaptureAsync(h.Contact, null, Ct);

        var context = h.Capabilities.ForFile(captured.Value.Context, Turn.PhotoAlone, canLoadDocument: false);

        Assert.Equal(new AssistantCapabilityReference[] { new("whatsapp.no-reply", 1), new("support.propose-request", 1) },
            context.AllowedCapabilities);
        Assert.Null(context.PreloadedCapabilities);
        Assert.Equal(new[] { new AssistantTerminalReference("assistant_proposal", 1) }, context.AllowedTerminals);
    }

    [Fact]
    public async Task A_form_chosen_for_a_spreadsheet_offers_only_that_form()
    {
        var h = WithAutomaticAgent();
        var captured = await h.Policy.CaptureAsync(h.Contact, null, Ct, spreadsheet: true);
        var chosen = Guid.NewGuid();

        var context = h.Capabilities.Focused(captured.Value.Context, chosen, spreadsheet: true);

        Assert.Equal(chosen, context.FocusDefinitionId);
        Assert.Equal(new AssistantCapabilityReference[] { new("forms.documents.candidates", 1), new("forms.documents.propose-rows", 1) },
            context.AllowedCapabilities);
        Assert.Null(context.PreloadedCapabilities);
        Assert.Equal(new[] { new AssistantTerminalReference("assistant_proposal", 1) }, context.AllowedTerminals);
    }

    // Casos del asistente: with a saved agent the engine preloads the agent, the form candidates and the history; the agent's reply
    // replaces «No responder», the offers come with the history and the automatic channel closes on up to three proposals.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task With_an_agent_the_engine_preloads_its_reads_and_the_reply_replaces_no_reply(bool automatic)
    {
        var h = new WhatsAppAssistantContextFixture();
        h.Agents.Agent = new(1, "es", new("Asistente", "", "", "", "", new("Te paso con una persona.", null)), [],
            WhatsAppAssistantAgentLimits.DefaultLimits);
        if (automatic) h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var context = (await h.Policy.CaptureAsync(h.Contact, automatic ? null : h.Operator.Id, Ct)).Value.Context;
        Assert.Equal(new AssistantCapabilityReference[] { new("whatsapp.agent", 2), new("forms.assistant-candidates", 1), new("whatsapp.agent-history", 1) },
            context.PreloadedCapabilities);
        Assert.DoesNotContain(context.AllowedCapabilities, capability => capability.Id is "whatsapp.no-reply" or "whatsapp.offered-forms"
            or "forms.assistant-candidates" or "whatsapp.agent" or "whatsapp.agent-history");
        foreach (var (id, version) in new[] { ("whatsapp.reply", 2), ("whatsapp.draft-reply", 2), ("whatsapp.agent-knowledge", 1), ("whatsapp.decline-form", 1), ("forms.propose-registration", 1) })
            Assert.Contains(new AssistantCapabilityReference(id, version), context.AllowedCapabilities);
        // Only the current versions are offered: both at once would go past the cap of sixteen.
        Assert.DoesNotContain(context.AllowedCapabilities, capability => capability is { Id: "whatsapp.reply" or "whatsapp.draft-reply", Version: 1 }
            or { Id: "whatsapp.draft-reply", Version: 3 });
        Assert.Equal(new[] { new AssistantTerminalReference("assistant_proposal", automatic ? 2 : 1) }, context.AllowedTerminals);
        // With a spreadsheet (the import), the automatic channel reaches the cap of sixteen definitions.
        Assert.Equal(automatic ? 16 : 8, context.AllowedCapabilities.Count + context.AllowedTerminals.Count);
    }

    [Theory]
    [InlineData("whatsapp.agent", 1, true)]
    [InlineData("whatsapp.agent", 2, true)]
    [InlineData("whatsapp.agent-history", 1, false)]
    public void A_turn_goes_with_the_saved_agent_with_either_version_of_its_read(string id, int version, bool expected)
    {
        var context = new AssistantChannelContext("whatsapp-assistant", Guid.NewGuid(), Guid.NewGuid(), "es", "UTC", new([], []), [], [])
            { PreloadedCapabilities = [new(id, version)] };

        Assert.Equal(expected, WhatsAppAssistantAccessPolicy.WithSavedAgent(context));
    }

    [Fact]
    public async Task With_an_agent_a_suggestion_after_a_capture_keeps_its_own_contract()
    {
        var h = new WhatsAppAssistantContextFixture();
        h.Agents.Agent = new(1, "es", new("Asistente", "", "", "", "", new("Te paso con una persona.", null)), [],
            WhatsAppAssistantAgentLimits.DefaultLimits);
        h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var c4 = h.Capabilities.ForCapturedRecord((await h.Policy.CaptureAsync(h.Contact, null, Ct)).Value.Context, Guid.NewGuid());
        Assert.Null(c4.PreloadedCapabilities);
        Assert.Equal(new[] { new AssistantTerminalReference("assistant_proposal", 1) }, c4.AllowedTerminals);
        Assert.Contains(new AssistantCapabilityReference("forms.propose-suggestion", 1), c4.AllowedCapabilities);
    }

    [Fact]
    public async Task Without_an_agent_the_contexts_are_the_ones_of_before()
    {
        var h = new WhatsAppAssistantContextFixture();
        h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        var context = (await h.Policy.CaptureAsync(h.Contact, null, Ct)).Value.Context;
        Assert.Null(context.PreloadedCapabilities);
        Assert.Contains(new AssistantCapabilityReference("whatsapp.no-reply", 1), context.AllowedCapabilities);
        Assert.Equal(new[] { new AssistantTerminalReference("assistant_proposal", 1) }, context.AllowedTerminals);
    }

    [Fact]
    public async Task Only_a_captured_response_context_offers_C4_and_fixes_the_exact_source()
    {
        var h = new WhatsAppAssistantContextFixture();
        var captured = await h.Policy.CaptureAsync(h.Contact, h.Operator.Id, Ct);
        Assert.True(captured.IsSuccess);
        Assert.Null(captured.Value.Context.SourceRecordId);
        Assert.DoesNotContain(captured.Value.Context.AllowedCapabilities, capability => capability.Id is "forms.suggestion-candidates" or "forms.propose-suggestion");
        var source = Guid.NewGuid();
        var c4 = h.Capabilities.ForCapturedRecord(captured.Value.Context, source);
        Assert.Equal(source, c4.SourceRecordId);
        Assert.Equal(AssistantInteractionMode.Manual, c4.InteractionMode);
        Assert.Contains(c4.AllowedCapabilities, capability => capability.Id == "forms.suggestion-candidates");
        Assert.DoesNotContain(c4.AllowedCapabilities, capability => capability.Id == "forms.assistant-candidates");
        var roundtrip = JsonSerializer.Deserialize<ArquitecturaBase.Application.Models.Assistant.AssistantChannelContext>(JsonSerializer.Serialize(c4, JsonSerializerOptions.Web), JsonSerializerOptions.Web);
        Assert.Equal(source, roundtrip!.SourceRecordId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_context_must_match_the_selected_mode(bool automatic)
    {
        var h=new WhatsAppAssistantContextFixture();if(!automatic)h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        Assert.True((await h.Policy.CaptureAsync(h.Contact,automatic?null:h.Operator.Id,Ct)).IsFailure);
    }
    [Fact]
    public async Task An_unlinked_contact_is_not_an_automatic_identity()
    { var h=new WhatsAppAssistantContextFixture();h.Contact.UnlinkUser();h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);Assert.True((await h.Policy.CaptureAsync(h.Contact,null,Ct)).IsFailure); }
    [Fact]
    public async Task A_closed_customer_window_blocks_an_automatic_context()
    {var h=new WhatsAppAssistantContextFixture();h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);h.Clock.Advance(TimeSpan.FromHours(24));Assert.True((await h.Policy.CaptureAsync(h.Contact,null,Ct)).IsFailure);}
    [Fact]
    public async Task An_unchanged_reference_can_be_revalidated_without_a_model_call()
    {var h=new WhatsAppAssistantContextFixture();var captured=await h.Policy.CaptureAsync(h.Contact,h.Operator.Id,Ct);Assert.True(captured.IsSuccess);Assert.Null(await h.Policy.RevalidateAsync(h.Contact,Reference(h,captured.Value.Context),Ct));}

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_configured_suggestion_ends_when_the_language_changes_or_the_window_closes(bool languageChanged)
    {
        var h = new WhatsAppAssistantContextFixture();
        var captured = await h.Policy.CaptureAsync(h.Contact, h.Operator.Id, Ct);
        var reference = Reference(h, captured.Value.Context) with
        {
            IsAlways = true, ActorUserId = null, ContextJson = null, CapturedCulture = "es",
            ContentExpiresAtUtc = h.Clock.GetUtcNow().UtcDateTime.AddHours(25),
        };
        Assert.Null(await h.Policy.RevalidateAsync(h.Contact, reference, Ct));

        if (languageChanged)
            await h.Users.UpdateProfileAsync(h.Subject.Id, h.Subject.DisplayName, "en", h.Subject.TimeZoneId, Ct);
        else
            h.Clock.Advance(TimeSpan.FromHours(24));

        var error = await h.Policy.RevalidateAsync(h.Contact, reference, Ct);
        Assert.Equal(languageChanged ? WhatsAppAssistantErrors.StateConflict : WhatsAppAssistantErrors.Unavailable, error);
    }

    [Fact]
    public async Task An_unlink_and_relink_to_the_same_account_invalidates_the_sealed_reference()
    {var h=new WhatsAppAssistantContextFixture();var captured=await h.Policy.CaptureAsync(h.Contact,h.Operator.Id,Ct);Assert.True(captured.IsSuccess);var row=Reference(h,captured.Value.Context);h.Contact.UnlinkUser();h.Contact.LinkUser(h.Subject.Id);Assert.NotNull(await h.Policy.RevalidateAsync(h.Contact,row,Ct));}
    [Theory]
    [InlineData(AssistantInteractionMode.Assistant)]
    [InlineData(AssistantInteractionMode.Unspecified)]
    public async Task A_crossed_interaction_mode_invalidates_the_captured_reference(AssistantInteractionMode mode)
    {
        var f = new WhatsAppAssistantContextFixture();
        var captured = await f.Policy.CaptureAsync(f.Contact, f.Operator.Id, Ct);
        Assert.True(captured.IsSuccess);
        var reference = Reference(f, captured.Value.Context with { InteractionMode = mode });
        Assert.Equal(WhatsAppAssistantErrors.StateConflict, await f.Policy.RevalidateAsync(f.Contact, reference, Ct));
    }

    // AB-352: the person may ask for the data; what is missing is a verified connection.
    [Fact]
    public async Task The_business_read_is_not_added_without_a_verified_connection()
    {
        var h = WithBusinessRead(new FakePersonalReadSource { SourceCodes = [] });

        var captured = await h.Policy.CaptureAsync(h.Contact, null, Ct);

        Assert.True(captured.IsSuccess);
        Assert.Equal(["forms.propose-registration", "forms.clarify-registration", "whatsapp.decline-form", "forms.missing-request.propose",
            "forms.catalog-filters.metadata", "forms.catalog-filters.propose", "forms.authoring.forms", "forms.authoring.catalogs",
            "forms.authoring.propose-form", "forms.authoring.propose-catalog", "forms.authoring.propose-import", "forms.authoring.decline",
            "whatsapp.reply", "whatsapp.draft-reply", "whatsapp.agent-knowledge"],
            captured.Value.Context.AllowedCapabilities.Select(capability => capability.Id));
    }

    // AB-352: the reference is still valid, so only the answer with data stops: its connection changed or the permission was lost.
    [Fact]
    public async Task An_answer_with_data_the_person_can_no_longer_see_does_not_go_out()
    {
        var h = WithBusinessRead(new FakePersonalReadSource());
        var captured = await h.Policy.CaptureAsync(h.Contact, null, Ct);
        Assert.True(captured.IsSuccess);
        var reference = Reference(h, captured.Value.Context) with { ActorUserId = h.Subject.Id, Kind = WhatsAppAssistantRequestKind.Automatic };
        var read = new AssistantReadProposal(Guid.NewGuid(), 7, []);
        Assert.Null(await h.Policy.RevalidateAsync(h.Contact, reference, Ct, read));

        Assert.Equal(WhatsAppAssistantErrors.Forbidden, await h.Policy.RevalidateAsync(h.Contact, reference, Ct, read with { Revision = 8 }));
        h.Permissions.Permissions[h.Subject.Id] = [];
        Assert.Equal(WhatsAppAssistantErrors.Forbidden, await h.Policy.RevalidateAsync(h.Contact, reference, Ct, read));
        Assert.Null(await h.Policy.RevalidateAsync(h.Contact, reference, Ct));
    }

    private static WhatsAppAssistantContextFixture WithAutomaticAgent()
    {
        var h = new WhatsAppAssistantContextFixture();
        h.Agents.Agent = new(1, "es", new("Asistente", "", "", "", "", new("Te paso con una persona.", null)), [],
            WhatsAppAssistantAgentLimits.DefaultLimits);
        h.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        return h;
    }

    private static WhatsAppAssistantContextFixture WithBusinessRead(FakePersonalReadSource source)
    {
        var h = WithAutomaticAgent();
        h.Permissions.Permissions[h.Subject.Id] = ["reports.read"];
        h.Sources.Add(source);
        return h;
    }

    private static WhatsAppAssistantReferenceRow Reference(WhatsAppAssistantContextFixture h,ArquitecturaBase.Application.Models.Assistant.AssistantChannelContext context)=>
        new(Guid.CreateVersion7(),h.Contact.Id,Guid.CreateVersion7(),h.Operator.Id,h.Subject.Id,WhatsAppAssistantRequestKind.Manual,h.Contact.ModeRevision,h.Contact.LinkRevision,JsonSerializer.Serialize(context,JsonSerializerOptions.Web),h.Clock.GetUtcNow().UtcDateTime.AddHours(1),WhatsAppAssistantRequestState.Pending,null,null,null);
}
