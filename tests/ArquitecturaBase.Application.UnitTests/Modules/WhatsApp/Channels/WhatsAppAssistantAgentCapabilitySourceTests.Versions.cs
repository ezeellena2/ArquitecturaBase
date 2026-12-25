using System.Text.Json;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Channels;

/// <summary>
/// I4 (AB-352): whatsapp.agent@2, whatsapp.reply@2 and whatsapp.draft-reply@2, which every channel offers, next to the first ones, which
/// are only read.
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

        const string help = "the form candidates by name (leave out any link, phone, email or price in it), data questions when the business query is available, the business information when it has confirmed facts, "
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
            Assert.Contains("Everything that you do not know about, blocked topics included, goes in one single answer for the whole message: one draft, "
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
            Assert.Contains("the handoff with reason requested only tells the person that it cannot be done, so it is one more of those actions", text, StringComparison.Ordinal);
            Assert.Contains("asking to talk to a person together with a form: propose only the handoff with reason requested", text, StringComparison.Ordinal);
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
    public async Task Only_the_second_draft_answers_without_a_case_with_the_same_checks_and_while_drafting_is_on()
    {
        var agent = Agent();
        var host = new Host();
        var off = new Host(agent with { Limits = agent.Limits with { AllowedActions = [WhatsAppAssistantActionKind.ExactText] } });
        var json = Draft(null, "Abrimos de lunes a viernes de 9 a 18.", "hours-1");

        var draft = await host.Source.ExecuteAsync(Request(DraftCapability, json, version: 2), Ct);
        var invented = await host.Source.ExecuteAsync(Request(DraftCapability, Draft(null, "Reservá en https://turnos.otro.com."), version: 2), Ct);

        var payload = Assert.IsType<WhatsAppAssistantDraftPayload>(draft.Value.Payload);
        Assert.Equal(("complete", "fallback", (Guid?)null, "Horario"), (draft.Value.State, payload.CaseSource, payload.CaseId, Assert.Single(payload.Used)));
        Assert.True(host.Source.ParseOutput(new(DraftCapability, 2), JsonSerializer.Serialize(payload, Web)).IsSuccess);
        Assert.Equal("rejected", invented.Value.State);
        Assert.True((await host.Source.ExecuteAsync(Request(DraftCapability, json), Ct)).IsFailure);
        Assert.True((await off.Source.ExecuteAsync(Request(DraftCapability, json, version: 2), Ct)).IsFailure);
        Assert.True((await host.Source.ExecuteAsync(Request(DraftCapability, Draft(Drafted, "Abrimos de 9 a 18.", "hours-1"), version: 2), Ct)).IsSuccess);
        using var schema = JsonDocument.Parse(Definition(DraftCapability, 2).InputSchemaJson);
        Assert.Equal(["own", "fallback"], Values(schema, "caseSource"));
        // A model with no qualified profile never gets it, like the first one.
        Assert.True(Definition(DraftCapability, 2).DraftsText);
    }

    private static AssistantCapabilityDefinition Definition(string id, int version) =>
        Assert.Single(new Host().Source.Definitions, definition => definition.Id == id && definition.Version == version);

    private static string?[] Values(JsonDocument schema, string property) =>
        [.. schema.RootElement.GetProperty("properties").GetProperty(property).GetProperty("enum").EnumerateArray().Select(value => value.GetString())];
}
