using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Domain.UnitTests.Modules.WhatsApp;

/// <summary>Casos del asistente (AS1-A, AS2, AS5): the main agent with its profile, cases, «Cualquier otra cosa» and limits.</summary>
public sealed class WhatsAppAssistantAgentTests
{
    private static readonly Guid Form = Guid.Parse("018f0000-0000-7000-8000-000000000001");

    [Fact]
    public void A_new_agent_is_the_main_one_in_its_original_language_and_unsaved()
    {
        var agent = WhatsAppAssistantAgent.Create("en");

        Assert.True(agent.IsMain);
        Assert.Equal("en", agent.OriginalCulture);
        Assert.Equal(0, agent.Revision);
        Assert.Throws<ArgumentException>(() => WhatsAppAssistantAgent.Create("pt"));
    }

    [Fact]
    public void Saving_normalizes_the_texts_and_advances_the_revision()
    {
        var agent = WhatsAppAssistantAgent.Create("es");

        var saved = agent.Update(Profile() with { Name = "  Asistente de Arquitectura Base  " },
            [Case(" Pide hablar con una persona. ", new(WhatsAppAssistantActionKind.Handoff, HandoffReason: " Pide hablar con una persona. "))],
            Limits() with { BlockedTopics = [" Precios ", "Reclamos"] });

        Assert.True(saved.IsSuccess);
        Assert.True(saved.Value);
        Assert.Equal(1, agent.Revision);
        Assert.Equal("Asistente de Arquitectura Base", agent.Profile.Name);
        Assert.Equal("Pide hablar con una persona.", agent.Cases[0].When);
        Assert.Equal("Pide hablar con una persona.", agent.Cases[0].Action.HandoffReason);
        Assert.Equal(["Precios", "Reclamos"], agent.Limits.BlockedTopics);
    }

    [Fact]
    public void Saving_without_changes_does_not_advance_the_revision()
    {
        var agent = WhatsAppAssistantAgent.Create("es");
        var hours = Case("Pregunta el horario.", ExactText());
        Assert.True(agent.Update(Profile(), [hours], Limits()).IsSuccess);

        var again = agent.Update(Profile() with { Name = " Asistente " }, [hours with { When = "Pregunta el horario. " }], Limits());

        Assert.True(again.IsSuccess);
        Assert.False(again.Value);
        Assert.Equal(1, agent.Revision);
    }

    [Fact]
    public void The_profile_needs_a_name_and_the_handoff_message_in_its_original_language()
    {
        var agent = WhatsAppAssistantAgent.Create("es");

        Assert.Equal(WhatsAppAssistantAgentErrors.Invalid, agent.Update(Profile() with { Name = " " }, [], Limits()).Error);
        Assert.Equal(WhatsAppAssistantAgentErrors.Invalid, agent.Update(Profile() with { HandoffMessage = new(null, "I'll hand you over.") }, [], Limits()).Error);
        Assert.True(WhatsAppAssistantAgent.Create("en").Update(Profile() with { HandoffMessage = new(null, "I'll hand you over.") }, [], Limits()).IsSuccess);
        Assert.Equal(0, agent.Revision);
    }

    [Fact]
    public void A_case_needs_what_its_action_asks_for()
    {
        Assert.False(Saves(Case("x", new(WhatsAppAssistantActionKind.SendForm))));
        Assert.True(Saves(Case("x", new(WhatsAppAssistantActionKind.SendForm, FormDefinitionId: Form))));
        Assert.False(Saves(Case("x", new(WhatsAppAssistantActionKind.ExactText, Text: new(" ", null)))));
        Assert.False(Saves(Case("x", new(WhatsAppAssistantActionKind.Handoff))));
        Assert.True(Saves(Case("x", new(WhatsAppAssistantActionKind.DraftedReply))));
        Assert.True(Saves(Case("x", new(WhatsAppAssistantActionKind.NoReply))));
        // Only what the action uses: a form on an exact text is an error, not something kept for later.
        Assert.False(Saves(Case("x", ExactText() with { FormDefinitionId = Form })));
        Assert.False(Saves(Case(" ", NoReply())));
        Assert.False(Saves(Case(new string('a', WhatsAppAssistantAgentLimits.WhenLength + 1), NoReply())));
    }

    [Fact]
    public void Buttons_follow_whatsapp_and_each_one_has_its_destination()
    {
        WhatsAppAssistantButton Button(string title) => new(new(title, null), WhatsAppAssistantButtonDestination.Handoff, null, null);
        WhatsAppAssistantAction Ask(params WhatsAppAssistantButton[] buttons) =>
            new(WhatsAppAssistantActionKind.AskButtons, Question: new("¿Fue una visita o una entrega?", null), Buttons: buttons);

        Assert.True(Saves(Case("x", Ask(new(new("Visita", null), WhatsAppAssistantButtonDestination.SendForm, Form, null),
            new(new("Horario", null), WhatsAppAssistantButtonDestination.ExactText, null, new("De 8 a 17.", null)), Button("Persona")))));
        Assert.False(Saves(Case("x", Ask())));
        Assert.False(Saves(Case("x", Ask(Button("a"), Button("b"), Button("c"), Button("d")))));
        Assert.False(Saves(Case("x", Ask(Button("Visita"), Button("visita ")))));
        Assert.False(Saves(Case("x", Ask(Button(new string('a', WhatsAppAssistantAgentLimits.ButtonTitleLength + 1))))));
        Assert.False(Saves(Case("x", Ask(new WhatsAppAssistantButton(new("Visita", null), WhatsAppAssistantButtonDestination.SendForm, null, null)))));
        Assert.False(Saves(Case("x", Ask(Button("Visita")) with { Question = null })));
    }

    // A button without its translation goes out with its original title (WhatsAppAssistantText.For) and WhatsApp refuses two equal
    // titles, so they are compared as the person sees them in each language, not only among the translations written.
    [Theory]
    [InlineData("es", "OK", null, "Listo", "OK", false)]
    [InlineData("es", "Listo", "OK", "OK", null, false)]
    [InlineData("en", null, "OK", "OK", "Done", false)]
    [InlineData("es", "OK", "  ", "Listo", "ok", false)]
    [InlineData("es", "OK", "Fine", "Listo", "OK", true)]
    public void Two_buttons_never_show_the_same_title_in_a_language_even_through_their_original(string original, string? firstEs, string? firstEn,
        string? secondEs, string? secondEn, bool saves)
    {
        WhatsAppAssistantButton Button(string? es, string? en) => new(new(es, en), WhatsAppAssistantButtonDestination.Handoff, null, null);
        var ask = new WhatsAppAssistantAction(WhatsAppAssistantActionKind.AskButtons, Question: new("¿Ya terminaste?", "Are you done?"),
            Buttons: [Button(firstEs, firstEn), Button(secondEs, secondEn)]);
        var profile = Profile() with { HandoffMessage = new("Te paso con una persona del equipo.", "I'll hand you over to someone on the team.") };

        Assert.Equal(saves, WhatsAppAssistantAgent.Create(original).Update(profile, [Case("x", ask)], Limits()).IsSuccess);
    }

    [Fact]
    public void Every_action_and_destination_has_to_be_allowed_for_the_agent()
    {
        var onlyTexts = Limits() with { AllowedActions = [WhatsAppAssistantActionKind.ExactText, WhatsAppAssistantActionKind.NoReply] };
        var handoffButton = new WhatsAppAssistantAction(WhatsAppAssistantActionKind.AskButtons, Question: new("¿Seguimos?", null),
            Buttons: [new(new("Persona", null), WhatsAppAssistantButtonDestination.Handoff, null, null)]);

        Assert.True(WhatsAppAssistantAgent.Create("es").Update(Profile(), [Case("x", ExactText())], onlyTexts).IsSuccess);
        Assert.False(WhatsAppAssistantAgent.Create("es").Update(Profile(), [Case("x", new(WhatsAppAssistantActionKind.DraftedReply))], onlyTexts).IsSuccess);
        Assert.False(WhatsAppAssistantAgent.Create("es").Update(Profile(), [Case("x", handoffButton)],
            onlyTexts with { AllowedActions = [WhatsAppAssistantActionKind.AskButtons, WhatsAppAssistantActionKind.NoReply] }).IsSuccess);
        Assert.False(WhatsAppAssistantAgent.Create("es").Update(Profile(), [], Limits() with { AllowedActions = [] }).IsSuccess);
    }

    [Fact]
    public void The_cases_are_bounded_and_each_keeps_its_own_identity()
    {
        var cases = Enumerable.Range(0, WhatsAppAssistantAgentLimits.Cases + 1).Select(index => Case($"Caso {index}", NoReply())).ToArray();
        var repeated = Case("Uno", NoReply());

        Assert.False(WhatsAppAssistantAgent.Create("es").Update(Profile(), cases, Limits()).IsSuccess);
        Assert.True(WhatsAppAssistantAgent.Create("es").Update(Profile(), cases[..^1], Limits()).IsSuccess);
        Assert.False(WhatsAppAssistantAgent.Create("es").Update(Profile(), [repeated, repeated with { When = "Dos" }], Limits()).IsSuccess);
        Assert.False(WhatsAppAssistantAgent.Create("es").Update(Profile(), [repeated with { Id = Guid.Empty }], Limits()).IsSuccess);
    }

    [Fact]
    public void The_limits_have_their_ranges()
    {
        bool Saves(WhatsAppAssistantLimits limits) => WhatsAppAssistantAgent.Create("es").Update(Profile(), [], limits).IsSuccess;

        Assert.True(Saves(Limits() with { MaxReplyLength = WhatsAppAssistantAgentLimits.MinReplyLength, DailyReplyLimit = WhatsAppAssistantAgentLimits.MaxDailyReplies }));
        Assert.False(Saves(Limits() with { MaxReplyLength = WhatsAppAssistantAgentLimits.MinReplyLength - 1 }));
        Assert.False(Saves(Limits() with { MaxReplyLength = WhatsAppAssistantAgentLimits.MaxReplyLength + 1 }));
        Assert.False(Saves(Limits() with { DailyReplyLimit = 0 }));
        Assert.True(Saves(Limits() with { DailyOfferLimit = WhatsAppAssistantAgentLimits.MinDailyOffers }));
        Assert.True(Saves(Limits() with { DailyOfferLimit = WhatsAppAssistantAgentLimits.MaxDailyOffers }));
        Assert.False(Saves(Limits() with { DailyOfferLimit = WhatsAppAssistantAgentLimits.MinDailyOffers - 1 }));
        Assert.False(Saves(Limits() with { DailyOfferLimit = WhatsAppAssistantAgentLimits.MaxDailyOffers + 1 }));
        Assert.True(Saves(Limits() with { MaxSpreadsheetLoads = WhatsAppAssistantAgentLimits.MinSpreadsheetLoads }));
        Assert.True(Saves(Limits() with { MaxSpreadsheetLoads = WhatsAppAssistantAgentLimits.MaxSpreadsheetLoads }));
        Assert.False(Saves(Limits() with { MaxSpreadsheetLoads = WhatsAppAssistantAgentLimits.MinSpreadsheetLoads - 1 }));
        Assert.False(Saves(Limits() with { MaxSpreadsheetLoads = WhatsAppAssistantAgentLimits.MaxSpreadsheetLoads + 1 }));
        Assert.True(Saves(Limits() with { MaxDocumentPages = WhatsAppAssistantAgentLimits.MinDocumentPages }));
        Assert.True(Saves(Limits() with { MaxDocumentPages = WhatsAppAssistantAgentLimits.MaxDocumentPages }));
        Assert.False(Saves(Limits() with { MaxDocumentPages = WhatsAppAssistantAgentLimits.MinDocumentPages - 1 }));
        Assert.False(Saves(Limits() with { MaxDocumentPages = WhatsAppAssistantAgentLimits.MaxDocumentPages + 1 }));
        Assert.True(Saves(Limits() with { DeclinedReofferDays = null }));
        Assert.True(Saves(Limits() with { DeclinedReofferDays = WhatsAppAssistantAgentLimits.MinDeclinedReofferDays }));
        Assert.True(Saves(Limits() with { DeclinedReofferDays = WhatsAppAssistantAgentLimits.MaxDeclinedReofferDays }));
        Assert.False(Saves(Limits() with { DeclinedReofferDays = WhatsAppAssistantAgentLimits.MinDeclinedReofferDays - 1 }));
        Assert.False(Saves(Limits() with { DeclinedReofferDays = WhatsAppAssistantAgentLimits.MaxDeclinedReofferDays + 1 }));
        Assert.False(Saves(Limits() with { BlockedTopics = ["Precios", "precios"] }));
        Assert.False(Saves(Limits() with { BlockedTopics = [" "] }));
        Assert.False(Saves(Limits() with { BlockedTopics = [.. Enumerable.Range(0, WhatsAppAssistantAgentLimits.BlockedTopics + 1).Select(index => $"Tema {index}")] }));
    }

    [Fact]
    public void A_fixed_text_goes_out_in_the_language_of_the_conversation_or_in_the_original()
    {
        var text = new WhatsAppAssistantText("Atendemos de 8 a 17.", null);

        Assert.Equal("Atendemos de 8 a 17.", text.For("en", "es"));
        Assert.Equal("We're open from 8 to 5.", (text with { En = "We're open from 8 to 5." }).For("en", "es"));
    }

    [Fact]
    public void The_defaults_answer_nothing_else_until_the_profile_is_saved()
    {
        var defaults = WhatsAppAssistantAgentLimits.DefaultLimits;

        // A message that matches no case gets no reply: «Cualquier otra cosa» left the product on 2026-12-21.
        Assert.Equal(new WhatsAppAssistantAction(WhatsAppAssistantActionKind.NoReply), WhatsAppAssistantAgent.NoCase);
        Assert.True(WhatsAppAssistantAgent.Create("es").SupportCaseActive);
        Assert.Equal(400, defaults.MaxReplyLength);
        Assert.Equal(10, defaults.DailyReplyLimit);
        Assert.Equal(2, defaults.DailyOfferLimit);
        Assert.Equal(3, defaults.MaxSpreadsheetLoads);
        Assert.Equal(10, defaults.MaxDocumentPages);
        Assert.Null(defaults.DeclinedReofferDays);
        Assert.Equal(WhatsAppAssistantAgentLimits.ConfigurableActions, defaults.AllowedActions);
    }

    [Fact]
    public void Support_request_action_takes_no_extra_fields_and_support_case_active_tracks_revision()
    {
        var agent = WhatsAppAssistantAgent.Create("es");
        Assert.True(agent.SupportCaseActive);

        // Own case accepts SupportRequest without extra fields even when Limits keeps the six configurable actions.
        Assert.True(Saves(Case("Reporta un problema con la app.", new(WhatsAppAssistantActionKind.SupportRequest))));
        Assert.False(Saves(Case("x", new(WhatsAppAssistantActionKind.SupportRequest, Instructions: "Extra"))));
        Assert.False(Saves(Case("x", new(WhatsAppAssistantActionKind.SupportRequest, FormDefinitionId: Form))));

        var first = agent.Update(Profile(), [], Limits(), supportCaseActive: false);
        Assert.True(first.IsSuccess && first.Value);
        Assert.False(agent.SupportCaseActive);
        Assert.Equal(1, agent.Revision);

        var unchanged = agent.Update(Profile(), [], Limits(), supportCaseActive: false);
        Assert.True(unchanged.IsSuccess && !unchanged.Value);
        Assert.Equal(1, agent.Revision);

        var reenabled = agent.Update(Profile(), [], Limits(), supportCaseActive: true);
        Assert.True(reenabled.IsSuccess && reenabled.Value);
        Assert.True(agent.SupportCaseActive);
        Assert.Equal(2, agent.Revision);
    }

    [Fact]
    public void Limits_saved_before_the_offer_limit_existed_offer_two_forms_a_day()
    {
        // The limits live in JSONB: an agent saved before TO1-A, or by the previous version while both run, has no dailyOfferLimit.
        const string saved = """{"blockedTopics":["Precios"],"cannotPromise":"","maxReplyLength":400,"dailyReplyLimit":10,"allowedActions":[1,5]}""";

        var limits = System.Text.Json.JsonSerializer.Deserialize<WhatsAppAssistantLimits>(saved, System.Text.Json.JsonSerializerOptions.Web)!;

        Assert.Equal(2, limits.DailyOfferLimit);
        Assert.Equal(10, limits.DailyReplyLimit);
    }

    [Fact]
    public void Limits_saved_before_the_spreadsheets_and_documents_limits_keep_the_values_of_before()
    {
        // RC2-B (2026-11-22): an agent saved before, or by the previous version while both run, has none of the three new limits.
        const string saved = """{"blockedTopics":[],"cannotPromise":"","maxReplyLength":400,"dailyReplyLimit":10,"allowedActions":[1,5],"dailyOfferLimit":4}""";

        var limits = System.Text.Json.JsonSerializer.Deserialize<WhatsAppAssistantLimits>(saved, System.Text.Json.JsonSerializerOptions.Web)!;

        Assert.Equal(4, limits.DailyOfferLimit);
        Assert.Equal(3, limits.MaxSpreadsheetLoads);
        Assert.Equal(10, limits.MaxDocumentPages);
        Assert.Null(limits.DeclinedReofferDays);
    }

    [Fact]
    public void The_limits_of_spreadsheets_and_documents_never_pass_what_the_channel_can_take()
    {
        Assert.Equal(WhatsAppAssistantRequest.MaxLoads, WhatsAppAssistantAgentLimits.MaxSpreadsheetLoads);
        Assert.Equal(WhatsAppMessage.MaxDocumentPages, WhatsAppAssistantAgentLimits.MaxDocumentPages);
    }

    [Fact]
    public void A_declined_form_is_never_offered_again_or_only_after_its_days()
    {
        var nowUtc = new DateTime(2026, 11, 22, 12, 0, 0, DateTimeKind.Utc);

        // Null: every decline of the conversation's link counts, as before RC2-B; with days, only the declines since then.
        Assert.Null(WhatsAppAssistantAgentLimits.DefaultLimits.DeclinedSinceUtc(nowUtc));
        Assert.Equal(nowUtc.AddDays(-7), (WhatsAppAssistantAgentLimits.DefaultLimits with { DeclinedReofferDays = 7 }).DeclinedSinceUtc(nowUtc));
    }

    // Both are stored as numbers in the saved cases: a value that moves changes what a saved case does.
    [Theory]
    [InlineData(typeof(WhatsAppAssistantActionKind), "SendForm=0, ExactText=1, DraftedReply=2, AskButtons=3, Handoff=4, NoReply=5, SupportRequest=6")]
    [InlineData(typeof(WhatsAppAssistantButtonDestination), "SendForm=0, ExactText=1, Handoff=2")]
    public void The_number_saved_for_each_action_and_button_destination_does_not_change(Type type, string saved) =>
        Assert.Equal(saved, string.Join(", ", Enum.GetNames(type).Select(name => $"{name}={(int)Enum.Parse(type, name)}")));

    private static bool Saves(WhatsAppAssistantCase @case) => WhatsAppAssistantAgent.Create("es").Update(Profile(), [@case], Limits()).IsSuccess;

    private static WhatsAppAssistantProfile Profile() => new("Asistente", "Soy el asistente.", "Cercano y breve.", "Responde consultas.",
        "No da precios.", new("Te paso con una persona del equipo.", null));

    private static WhatsAppAssistantCase Case(string when, WhatsAppAssistantAction action) =>
        new(Guid.CreateVersion7(), when, WhatsAppAssistantInputType.Any, true, action);

    private static WhatsAppAssistantAction ExactText() => new(WhatsAppAssistantActionKind.ExactText, Text: new("Atendemos de 8 a 17.", null));
    private static WhatsAppAssistantAction NoReply() => new(WhatsAppAssistantActionKind.NoReply);
    private static WhatsAppAssistantLimits Limits() => WhatsAppAssistantAgentLimits.DefaultLimits;
}
