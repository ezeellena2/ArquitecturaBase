using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Channels;

/// <summary>
/// I4 (AB-352): whatsapp.agent@2, whatsapp.reply@2 and whatsapp.draft-reply@3 are offered. Earlier versions remain readable.
/// </summary>
public sealed partial class WhatsAppAssistantAgentCapabilitySourceTests
{
    private const string ReplyCapability = WhatsAppAssistantAgentCapabilitySource.ReplyId;
    private const string DraftCapability = WhatsAppAssistantAgentCapabilitySource.DraftId;
    private const string AgentCapability = WhatsAppAssistantAgentCapabilitySource.AgentId;

    // The second agent changes only what the model is told to do with it: the read, its budget and its schemas are the first one's.
    [Fact]
    public async Task Both_versions_of_the_agent_read_the_same()
    {
        var host = new Host();

        var first = await host.Source.ExecuteAsync(Request(AgentCapability, "{}"), Ct);
        var second = await host.Source.ExecuteAsync(Request(AgentCapability, "{}", version: 2), Ct);

        var output = JsonSerializer.Serialize(second.Value.Payload, second.Value.Payload!.GetType(), Web);
        Assert.Equal(JsonSerializer.Serialize(first.Value.Payload, first.Value.Payload!.GetType(), Web), output);
        Assert.True(host.Source.ParseOutput(new(AgentCapability, 2), output).IsSuccess);
        Assert.Equal(Definition(AgentCapability, 1), Definition(AgentCapability, 2) with { Version = 1, Description = Definition(AgentCapability, 1).Description },
            (left, right) => JsonSerializer.Serialize(left, Web) == JsonSerializer.Serialize(right, Web));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    [InlineData(2, 1)]
    [InlineData(2, 2)]
    public async Task A_reply_and_a_draft_take_either_version_of_the_agent_read_in_this_turn(int agentVersion, int version)
    {
        var host = new Host();
        AssistantObservedRead[] reads = [AgentRead(Turn) with { Capability = new(AgentCapability, agentVersion) }];

        Assert.True((await host.Source.ExecuteAsync(Request(ReplyCapability, Reply("own", Hours, "exactText", null, "Motivo."), reads: reads, version: version), Ct)).IsSuccess);
        Assert.True((await host.Source.ExecuteAsync(Request(DraftCapability, Draft(Drafted, "Abrimos de 9 a 18.", "hours-1"), reads: reads, version: version), Ct)).IsSuccess);
    }

    // What the assistant can help with is named the same way everywhere, and none of the three sends the model somewhere another rejects.
    [Fact]
    public void The_second_versions_tell_the_model_the_same()
    {
        string agent = Definition(AgentCapability, 2).Description, reply = Definition(ReplyCapability, 2).Description, draft = Definition(DraftCapability, 2).Description;

        const string help = "the form candidates by name (leave out any link, phone, email or price in it), data questions when the business query is available, the business information when you read it in this turn and it has confirmed facts, "
            + "telling about a problem with the app or asking for an improvement when you have the tool that proposes a support request (in those words, not as support), "
            + "and talking to a person when handoff is in allowedActions";
        Assert.Contains(help, agent, StringComparison.Ordinal);
        Assert.Contains(help, draft, StringComparison.Ordinal);
        foreach (var text in new[] { agent, draft })
        {
            Assert.Contains("say that you do not have it", text, StringComparison.Ordinal);
            Assert.Contains("offers nothing and never says that you do not know", text, StringComparison.Ordinal);
            Assert.Contains("A blocked topic is never answered", text, StringComparison.Ordinal);
        }

        foreach (var text in new[] { agent, reply })
        {
            Assert.Contains("handoff with reason requested", text, StringComparison.Ordinal);
            Assert.Contains("Not knowing is never a reason for a handoff or noReply", text, StringComparison.Ordinal);
            Assert.Contains("cannotHelp", text, StringComparison.Ordinal);
            Assert.Contains("greeting", text, StringComparison.Ordinal);
        }

        // The agent shows supportCase also when this person cannot ask for support: the tool decides.
        Assert.Contains("supportCase, and a case whose action is supportRequest, can be there without that tool: then this person cannot make a support request here, "
            + "so go on as if that case were not there and never offer it", agent, StringComparison.Ordinal);

        // The engine takes the business query only alone and first, and rejects the whole turn otherwise.
        foreach (var text in new[] { agent, reply })
        {
            Assert.Contains("the business query must be the first and only call, because with any other one before it or next to it, a read or a draft included, the whole turn fails",
                text, StringComparison.Ordinal);
            Assert.Contains("propose only the support request, whatever else it asks", text, StringComparison.Ordinal);
            Assert.Contains("with the reply cannotHelp in the place of a data question", text, StringComparison.Ordinal);
        }

        Assert.Contains("A data question goes to the business query, alone", draft, StringComparison.Ordinal);

        // Everything it does not know is one message, which lists once what it can help with.
        foreach (var text in new[] { agent, reply, draft })
        {
            Assert.Contains("Everything that you do not know about, blocked topics included when handoff is not in allowedActions, goes in one single answer for the whole message: one draft, "
                + "or one cannotHelp when you cannot draft, never both", text, StringComparison.Ordinal);
            // «No responder» gives way only to what it can do; the drafted «no sé», greeting or thanks depend on this text alone.
            Assert.Contains("a support request, a person, or a blocked topic when handoff is in allowedActions), do only that, as if it had come alone, without a noReply", text,
                StringComparison.Ordinal);
            Assert.Contains("if the rest is only a greeting, a thanks or something that you do not know, propose only noReply with that case, without a draft, a greeting or a cannotHelp",
                text, StringComparison.Ordinal);
        }

        // A handoff goes alone in both, and a support request asked with it is still never left out. With Derivar off, asking for a person
        // is only told that it cannot be done, so it goes with the answer to the rest, except a form (the owner, 2026-12-25).
        foreach (var text in new[] { agent, reply })
        {
            Assert.Contains("a person who asks to talk to one, a blocked topic or a case that hands off: propose only that handoff, whatever else it asks", text, StringComparison.Ordinal);
            Assert.Contains("the handoff with reason requested only tells the person that it cannot be done, so it is one more of those replies", text, StringComparison.Ordinal);
            Assert.Contains("asking to talk to a person together with one of the actions that go alone below: propose only the handoff with reason requested", text, StringComparison.Ordinal);
        }

        Assert.Contains("leave that to the reply handoff with reason requested", draft, StringComparison.Ordinal);

        Assert.DoesNotContain("anything else gets noReply", agent, StringComparison.Ordinal);
        Assert.DoesNotContain("If information is missing", draft, StringComparison.Ordinal);
        Assert.All(new[] { agent, reply, draft }, text =>
        {
            Assert.Contains("only gives thanks or asks for nothing", text, StringComparison.Ordinal);
            Assert.DoesNotContain("unknown", text, StringComparison.Ordinal);
        });
    }

    // Asking for a form without saying which is something it can do, with any number of forms: the tool that asks takes two or three.
    [Fact]
    public void The_second_versions_ask_which_form_when_the_person_does_not_say_it()
    {
        foreach (var id in new[] { AgentCapability, ReplyCapability, DraftCapability })
        {
            var text = Definition(id, 2).Description;
            Assert.Contains("Asking to fill in, load or send a form without saying which one is something that you can do, alone or next to a greeting, a thanks or something that matches a noReply case: "
                + "never stay silent and never say that you do not know", text, StringComparison.Ordinal);
            Assert.Contains("with two or three that plausibly match, propose the question about which form with its tool; with four or more, propose one draft without a case that asks which one and names them, "
                + "one line for each, as many as fit in the maximum reply length", text, StringComparison.Ordinal);
            Assert.Contains("That question goes alone", text, StringComparison.Ordinal);
            Assert.Contains("a form, also without saying which one, or another of the actions that go alone", text, StringComparison.Ordinal);
        }
    }

    // What it can help with is a list like the server's, with the business information only after reading it, and never before a data question.
    [Fact]
    public void The_second_versions_list_what_they_can_help_with_after_reading_the_business_information()
    {
        foreach (var id in new[] { AgentCapability, DraftCapability })
        {
            var text = Definition(id, 2).Description;
            Assert.Contains("one line for each of those things, all of them and nothing else", text, StringComparison.Ordinal);
            Assert.Contains("the line of a form says that it is a form to fill in and gives its name", text, StringComparison.Ordinal);
            Assert.Contains("If they do not all fit in the maximum reply length, leave out the last forms, never something else", text, StringComparison.Ordinal);
            Assert.Contains("read the business information, unless you already read it in this turn: name it only when it has confirmed facts, and leave it out when it is empty or could not be read",
                text, StringComparison.Ordinal);
            Assert.Contains("A message whose data question goes to the business query has neither this list nor that read: the business query is still the first and only call", text, StringComparison.Ordinal);
        }

        foreach (var id in new[] { AgentCapability, ReplyCapability, DraftCapability })
        {
            var text = Definition(id, 2).Description;
            Assert.Contains("also when a case matched and the business did not load the detail that the person asks for", text, StringComparison.Ordinal);
            Assert.Contains("Never say or suggest that a detail nobody loaded is given in another way or place", text, StringComparison.Ordinal);
        }
    }

    // The server takes together only replies and drafts (WhatsAppAssistantReplyPolicy.IsAgent), and the engine takes the business query only
    // alone: everything else a conversation offers has to be named as an action that goes alone. A new capability fails here until it is.
    [Fact]
    public async Task Every_capability_that_the_server_does_not_take_with_another_is_named_as_one_that_goes_alone()
    {
        const string alone = "a form, a question about which form, loading the file of the conversation (a document or a spreadsheet), "
            + "building or importing a form or a catalog, saying why none is built yet, and recording a form that is missing";
        var named = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["forms.propose-registration"] = alone, ["forms.clarify-registration"] = alone,
            ["forms.documents.propose-entry"] = alone, ["forms.documents.propose-rows"] = alone,
            ["forms.authoring.propose-form"] = alone, ["forms.authoring.propose-catalog"] = alone, ["forms.authoring.propose-import"] = alone,
            ["forms.catalog-filters.propose"] = alone, ["forms.authoring.decline"] = alone, ["forms.missing-request.propose"] = alone,
            ["whatsapp.decline-form"] = "Recording that the person declined a form offer goes alone too: a greeting or a thanks next to it gets no action, and when the message asks for anything else, leave it out",
            [FakeSupportRequestChannel.Capability.Id] = "propose only the support request, whatever else it asks",
            [AssistantReadProposal.Reference.Id] = "a data question goes alone",
        };
        string[] reads = ["whatsapp.agent-knowledge", "forms.catalog-filters.metadata", "forms.authoring.forms", "forms.authoring.catalogs", "forms.documents.candidates"];

        var offered = await OfferedAsync();

        Assert.Equal([DraftCapability, ReplyCapability], offered.Except(reads).Except(named.Keys).Order(StringComparer.Ordinal));
        Assert.Empty(named.Keys.Concat(reads).Except(offered));
        string agent = Definition(AgentCapability, 2).Description, reply = Definition(ReplyCapability, 2).Description, draft = Definition(DraftCapability, 2).Description;
        foreach (var text in new[] { agent, reply })
        {
            Assert.All(named.Values, phrase => Assert.Contains(phrase, text, StringComparison.Ordinal));
            Assert.Contains("Only replies and drafts go together", text, StringComparison.Ordinal);
        }

        Assert.Contains("never with " + alone.Replace(", and recording", ", or recording", StringComparison.Ordinal), draft, StringComparison.Ordinal);
    }

    // What the conversation of a person who can use everything offers, with a text, a document and a spreadsheet.
    private static async Task<HashSet<string>> OfferedAsync()
    {
        var host = new WhatsAppAssistantContextFixture();
        host.Contact.ChangeMode(WhatsAppConversationMode.Assistant, null, DateTime.UnixEpoch);
        host.Agents.Agent = Agent() with { SupportCaseActive = true };
        host.Support.Installed = true;
        host.Support.Requesters.Add(host.Subject.Id);
        host.Sources.Add(new FakePersonalReadSource());
        host.Permissions.Permissions[host.Subject.Id] = ["reports.read"];
        var text = (await host.Policy.CaptureAsync(host.Contact, null, Ct)).Value.Context;
        var spreadsheet = (await host.Policy.CaptureAsync(host.Contact, null, Ct, spreadsheet: true)).Value.Context;
        var document = host.Capabilities.ForFile(text, AssistantConversationTurn.DocumentWithRequest);
        var rows = host.Capabilities.ForFile(spreadsheet, AssistantConversationTurn.SpreadsheetWithRequest);
        return [.. new[] { text, document, rows }.SelectMany(context => context.AllowedCapabilities).Select(capability => capability.Id)];
    }

    // Its fixed texts depend on the person, so the proposal carries none: the channel writes them when it answers.
    [Theory]
    [InlineData("cannotHelp")]
    [InlineData("greeting")]
    public async Task A_fixed_text_without_a_case_is_only_of_the_second_reply(string kind)
    {
        var host = new Host();
        var json = Reply("fallback", null, kind, null, "No encaja en ningún caso.");

        var reply = await host.Source.ExecuteAsync(Request(ReplyCapability, json, version: 2), Ct);

        var payload = Assert.IsType<WhatsAppAssistantReplyPayload>(reply.Value.Payload);
        Assert.Equal((kind, "fallback", (Guid?)null, (string?)null, "No encaja en ningún caso."),
            (payload.Kind, payload.CaseSource, payload.CaseId, payload.Text, payload.Reason));
        Assert.True((await host.Source.ExecuteAsync(Request(ReplyCapability, json), Ct)).IsFailure);
        var output = JsonSerializer.Serialize(payload, Web);
        Assert.True(host.Source.ParseOutput(new(ReplyCapability, 2), output).IsSuccess);
        Assert.True(host.Source.ParseOutput(new(ReplyCapability, 1), output).IsFailure);
        // With a case or a handoff reason it is not one of these.
        Assert.True((await host.Source.ExecuteAsync(Request(ReplyCapability, Reply("own", Hours, kind, null, "Motivo."), version: 2), Ct)).IsFailure);
        Assert.True((await host.Source.ExecuteAsync(Request(ReplyCapability, Reply("fallback", null, kind, "requested", "Motivo."), version: 2), Ct)).IsFailure);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_person_asked_without_a_case_is_only_of_the_second_reply_even_with_handoff_turned_off(bool allowed)
    {
        var agent = Agent();
        var host = new Host(allowed ? agent : agent with { Limits = agent.Limits with { AllowedActions = [WhatsAppAssistantActionKind.ExactText] } });
        var json = Reply("fallback", null, "handoff", "requested", "Pide una persona.");

        var reply = await host.Source.ExecuteAsync(Request(ReplyCapability, json, version: 2), Ct);

        var payload = Assert.IsType<WhatsAppAssistantReplyPayload>(reply.Value.Payload);
        Assert.Equal(("handoff", "fallback", "requested", allowed ? "Te paso con una persona del equipo." : null),
            (payload.Kind, payload.CaseSource, payload.HandoffReasonCode, payload.Text));
        Assert.True(host.Source.ParseOutput(new(ReplyCapability, 2), JsonSerializer.Serialize(payload, Web)).IsSuccess);
        Assert.True((await host.Source.ExecuteAsync(Request(ReplyCapability, json), Ct)).IsFailure);
        Assert.True((await host.Source.ExecuteAsync(Request(ReplyCapability, Reply("own", Person, "handoff", "requested", "Motivo."), version: 2), Ct)).IsFailure);
    }

    [Fact]
    public async Task The_second_reply_has_no_unknown_reason_and_the_first_one_keeps_it()
    {
        var host = new Host();
        var json = Reply("fallback", null, "handoff", "unknown", "No lo sabe.");

        var first = await host.Source.ExecuteAsync(Request(ReplyCapability, json), Ct);

        Assert.True(first.IsSuccess);
        Assert.True((await host.Source.ExecuteAsync(Request(ReplyCapability, json, version: 2), Ct)).IsFailure);
        var output = JsonSerializer.Serialize(first.Value.Payload, first.Value.Payload!.GetType(), Web);
        Assert.True(host.Source.ParseOutput(new(ReplyCapability, 1), output).IsSuccess);
        Assert.True(host.Source.ParseOutput(new(ReplyCapability, 2), output).IsFailure);
        using var schema = JsonDocument.Parse(Definition(ReplyCapability, 2).InputSchemaJson);
        Assert.Equal(["exactText", "askButtons", "handoff", "noReply", "cannotHelp", "greeting"], Values(schema, "kind"));
        Assert.Equal(["case", "blockedTopic", "requested", null], Values(schema, "handoffReason"));
        Assert.DoesNotContain("unknown", Definition(ReplyCapability, 2).Description, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("exactText", "own", null)]
    [InlineData("askButtons", "own", null)]
    [InlineData("handoff", "own", "case")]
    [InlineData("handoff", "fallback", "blockedTopic")]
    [InlineData("noReply", "fallback", null)]
    public async Task What_both_replies_share_is_proposed_the_same_way(string kind, string source, string? handoffReason)
    {
        var host = new Host();
        Guid? caseId = source == "fallback" ? null : kind switch { "exactText" => Hours, "askButtons" => Question, _ => Person };
        var json = Reply(source, caseId, kind, handoffReason, "Motivo.");

        var first = await host.Source.ExecuteAsync(Request(ReplyCapability, json), Ct);
        var second = await host.Source.ExecuteAsync(Request(ReplyCapability, json, version: 2), Ct);

        var expected = JsonSerializer.Serialize(first.Value.Payload, first.Value.Payload!.GetType(), Web);
        var output = JsonSerializer.Serialize(second.Value.Payload, second.Value.Payload!.GetType(), Web);
        Assert.Equal(expected, output);
        Assert.True(host.Source.ParseOutput(new(ReplyCapability, 2), output).IsSuccess);
    }

    [Fact]
    public void The_third_draft_keeps_the_contract_and_distinguishes_no_candidates_from_no_evidence_and_a_named_request()
    {
        var previous = Definition(DraftCapability, 2);
        var current = Definition(DraftCapability, 3);
        Assert.Empty(previous.Conversation);
        Assert.NotEmpty(current.Conversation);
        Assert.Equivalent(previous, current with { Version = 2, Description = previous.Description, Conversation = previous.Conversation }, strict: true);
        Assert.DoesNotContain("no forms available", previous.Description, StringComparison.Ordinal);
        foreach (var phrase in new[]
        {
            "alone or next to a greeting, a thanks or something that matches a noReply case",
            "With one form candidate, propose it", "with two or three that plausibly match, propose the question about which form with its tool",
            "with four or more, propose one draft without a case", "as many as fit in the maximum reply length", "That question goes alone",
            "only the tools and actions allowed this turn", "complete, valid", "isComplete is true and forms is empty",
            "no forms available for them to fill in here", "Never ask which one, invent names, promise delivery or record an unspecified missing form",
            "missing, failed or partial read", "cannot verify availability", "names a form", "missing form tool", "declined offer or a quota limit",
            "draftedReply", "cannotHelp", "follow the order of the agent and the reply",
        }) Assert.Contains(phrase, current.Description, StringComparison.Ordinal);
    }

    [Fact]
    public void Only_the_third_draft_distinguishes_regular_hours_a_specific_day_an_exception_and_missing_facts()
    {
        var text = Definition(DraftCapability, 3).Description;
        Assert.DoesNotContain("regular hours", Definition(DraftCapability, 2).Description, StringComparison.Ordinal);
        Assert.Contains("read the confirmed business information", text, StringComparison.Ordinal);
        Assert.Contains("regular hours with the weekdays they apply to", text, StringComparison.Ordinal);
        Assert.Contains("today, a weekday or a specific date", text, StringComparison.Ordinal);
        Assert.Contains("original message time", text, StringComparison.Ordinal);
        Assert.Contains("confirmed exception for that date overrides", text, StringComparison.Ordinal);
        Assert.Contains("Never infer holidays", text, StringComparison.Ordinal);
        Assert.Contains("missing day is not a closed day", text, StringComparison.Ordinal);
        Assert.Contains("only the clarification needed", text, StringComparison.Ordinal);
        Assert.Contains("numeric dates", text, StringComparison.Ordinal);
        Assert.Contains("conversation's language", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Drafts_since_the_second_answer_without_a_case_with_the_same_checks_and_while_drafting_is_on(int version)
    {
        var agent = Agent();
        var host = new Host();
        var off = new Host(agent with { Limits = agent.Limits with { AllowedActions = [WhatsAppAssistantActionKind.ExactText] } });
        var json = Draft(null, "Abrimos de lunes a viernes de 9 a 18.", "hours-1");

        var draft = await host.Source.ExecuteAsync(Request(DraftCapability, json, version: version), Ct);
        var invented = await host.Source.ExecuteAsync(Request(DraftCapability, Draft(null, "Reservá en https://turnos.otro.com."), version: version), Ct);

        var payload = Assert.IsType<WhatsAppAssistantDraftPayload>(draft.Value.Payload);
        Assert.Equal(("complete", "fallback", (Guid?)null, "Horario"), (draft.Value.State, payload.CaseSource, payload.CaseId, Assert.Single(payload.Used)));
        Assert.True(host.Source.ParseOutput(new(DraftCapability, version), JsonSerializer.Serialize(payload, Web)).IsSuccess);
        Assert.Equal("rejected", invented.Value.State);
        Assert.True((await host.Source.ExecuteAsync(Request(DraftCapability, json), Ct)).IsFailure);
        Assert.True((await off.Source.ExecuteAsync(Request(DraftCapability, json, version: version), Ct)).IsFailure);
        Assert.True((await host.Source.ExecuteAsync(Request(DraftCapability, Draft(Drafted, "Abrimos de 9 a 18.", "hours-1"), version: version), Ct)).IsSuccess);
        Assert.True((await host.Source.ExecuteAsync(Request(DraftCapability, json, reads: [], version: version), Ct)).IsFailure);
        using var schema = JsonDocument.Parse(Definition(DraftCapability, version).InputSchemaJson);
        Assert.Equal(["own", "fallback"], Values(schema, "caseSource"));
        // It drafts text for people, like the first one; any model the installation chose gets it (ADR 0046).
        Assert.True(Definition(DraftCapability, version).DraftsText);
    }

    private static AssistantCapabilityDefinition Definition(string id, int version) =>
        Assert.Single(new Host().Source.Definitions, definition => definition.Id == id && definition.Version == version);

    private static string?[] Values(JsonDocument schema, string property) =>
        [.. schema.RootElement.GetProperty("properties").GetProperty(property).GetProperty("enum").EnumerateArray().Select(value => value.GetString())];
}
