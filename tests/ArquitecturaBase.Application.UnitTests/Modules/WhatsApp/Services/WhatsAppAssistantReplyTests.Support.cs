using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using Turn = ArquitecturaBase.Application.Models.Assistant.AssistantConversationTurn;

namespace ArquitecturaBase.Application.UnitTests.Modules.WhatsApp.Services;

/// <summary>
/// CO4-B (AB-352): the support request in what the assistant says it can help with, only for who has its function in this turn, and in
/// a message that also asks for something else.
/// </summary>
public sealed partial class WhatsAppAssistantReplyTests
{
    private const string SupportLine = "\n• Contar un problema con la app o pedir una mejora";
    private static readonly AssistantCapabilityReference SupportCapability = FakeSupportRequestChannel.Capability;
    private static readonly SupportRequestProposalPayload SupportPayload = new("problem", "No abre", "La app no abre.", null);

    // The support case is active for both, so the model sees it in both: only the function of this turn decides.
    [Theory]
    [InlineData("cannotHelp", true, "No sé contestarte sobre eso.")]
    [InlineData("cannotHelp", false, "No sé contestarte sobre eso.")]
    [InlineData("greeting", true, "¡Hola!")]
    [InlineData("greeting", false, "¡Hola!")]
    public async Task A_fixed_text_names_the_support_request_only_for_who_can_make_it_here(string kind, bool can, string opening)
    {
        var (arranged, context) = await SupportAsync(can);
        Assert.True(WhatsAppAssistantSupportPolicy.HasActiveSupportCase(arranged.Agents.Agent));
        Assert.Equal(can, context.AllowedCapabilities.Contains(SupportCapability));

        await CompleteAsync(arranged, ReplyV2, Fixed(kind));

        Assert.Equal(opening + " Te puedo ayudar con:" + (can ? SupportLine : "") + "\n• Hablar con una persona", Assert.Single(arranged.Host.Conversation.Outgoing).Body);
    }

    [Theory]
    [InlineData("cannotHelp", true)]
    [InlineData("cannotHelp", false)]
    [InlineData("greeting", true)]
    [InlineData("greeting", false)]
    public async Task The_support_request_is_named_in_the_language_of_the_conversation(string kind, bool can)
    {
        var (arranged, context) = await SupportAsync(can);

        var texts = await arranged.Host.Context.CannotHelp(arranged.Host.Forms, arranged.Agents).ListTextsAsync(
            [new(Guid.NewGuid(), Guid.NewGuid(), ReplyV2, Fixed(kind), AssistantCapabilityRole.None)], context with { Culture = "en" }, Ct);

        Assert.Equal((kind == "greeting" ? "Hi!" : "I can't answer that.") + " I can help you with:"
            + (can ? "\n• Reporting a problem with the app or asking for an improvement" : "") + "\n• Talking to a person", texts[kind]);
    }

    // What the turn offered, and what still holds when it answers.
    [Theory]
    [InlineData("permission")]
    [InlineData("case")]
    [InlineData("uninstalled")]
    [InlineData("spreadsheet")]
    public async Task The_support_request_is_not_named_when_the_turn_lacks_it_or_the_person_lost_it(string what)
    {
        var (arranged, context) = await SupportAsync(can: true);
        var host = arranged.Host.Context;
        if (what == "permission") host.Support.Requesters.Clear();
        if (what == "uninstalled") host.Support.Installed = false;
        if (what == "case") arranged.Agents.Agent = arranged.Agents.Agent! with { SupportCaseActive = false };
        if (what == "spreadsheet") context = host.Capabilities.ForFile(context, Turn.SpreadsheetWithRequest);

        var texts = await host.CannotHelp(arranged.Host.Forms, arranged.Agents).ListTextsAsync(
            [new(Guid.NewGuid(), Guid.NewGuid(), ReplyV2, CannotHelp, AssistantCapabilityRole.None)], context, Ct);

        Assert.Equal("No sé contestarte sobre eso. Te puedo ayudar con:\n• Hablar con una persona", texts["cannotHelp"]);
    }

    [Fact]
    public async Task The_line_of_the_support_request_counts_for_the_length_of_the_message()
    {
        var (arranged, _) = await SupportAsync(can: true);
        // The forms fill the message to the last character only without the line of the support request.
        const string Rest = "No sé contestarte sobre eso. Te puedo ayudar con:\n• Hablar con una persona";
        var room = WhatsAppMessage.MaxBodyLength - Rest.Length;
        int[] lengths = [.. Enumerable.Repeat(100, (room / 103) - 1), 100 + (room % 103)];
        arranged.Host.Forms.Offerable[arranged.Host.Context.Subject.Id] =
            [.. lengths.Select(length => new StructuredAssistantFormRow(Guid.NewGuid(), new string('a', length), "Cuando lo pide."))];

        await CompleteAsync(arranged, ReplyV2, CannotHelp);

        var body = Assert.Single(arranged.Host.Conversation.Outgoing).Body!;
        Assert.InRange(body.Length, WhatsAppMessage.MaxBodyLength - 250, WhatsAppMessage.MaxBodyLength);
        Assert.EndsWith("a" + SupportLine + "\n• Hablar con una persona", body, StringComparison.Ordinal);
    }

    // With Derivar off nobody takes the conversation, so the support request is what goes out, whatever came with it.
    [Theory]
    [InlineData("person")]
    [InlineData("exact")]
    [InlineData("draft")]
    [InlineData("cannotHelp")]
    [InlineData("form")]
    [InlineData("blockedTopic")]
    public async Task With_handoff_turned_off_a_support_request_with_something_else_goes_out(string other)
    {
        foreach (var supportFirst in new[] { true, false })
        {
            var (arranged, _) = await SupportAsync(can: true, Without(WhatsAppAssistantActionKind.Handoff));

            await CompleteManyAsync(arranged, WithSupport(other, supportFirst));

            var outgoing = Assert.Single(arranged.Host.Conversation.Outgoing);
            Assert.StartsWith("*Pedido al soporte de la app · Problema*\n*No abre*", outgoing.Body, StringComparison.Ordinal);
            Assert.Equal(["Crear pedido", "Cambiar algo"], outgoing.QuickReplies.Select(button => button.Title));
            Assert.Equal(WhatsAppAssistantActionKind.SupportRequest, Record(outgoing).Kind);
            Assert.Equal((WhatsAppConversationMode.Assistant, false), (arranged.Host.Context.Contact.Mode, arranged.Host.Context.Contact.NeedsPerson));
        }
    }

    // With Derivar allowed it keeps handing off, as the owner decided.
    [Theory]
    [InlineData("person", "requested")]
    [InlineData("exact", "replyNotAllowed")]
    [InlineData("cannotHelp", "replyNotAllowed")]
    [InlineData("form", "replyNotAllowed")]
    public async Task With_handoff_allowed_a_support_request_with_something_else_hands_off(string other, string code)
    {
        foreach (var supportFirst in new[] { true, false })
        {
            var (arranged, _) = await SupportAsync(can: true);

            await CompleteManyAsync(arranged, WithSupport(other, supportFirst));

            Assert.True(Assert.Single(arranged.Host.Conversation.Outgoing).IsAssistantHandoff);
            Assert.Equal((WhatsAppConversationMode.Manual, code), (arranged.Host.Context.Contact.Mode, arranged.Host.Context.Contact.HandoffReasonCode));
        }
    }

    // Criterion 10: a load at its cap and a form over the day's offers matched a form; when the engine failed nobody knows.
    [Theory]
    [InlineData("offer", WhatsAppAssistantCaseSource.Form)]
    [InlineData("load", WhatsAppAssistantCaseSource.Form)]
    [InlineData("failure", WhatsAppAssistantCaseSource.Fallback)]
    public async Task A_notice_in_the_place_of_a_form_does_not_say_that_no_case_matched(string what, WhatsAppAssistantCaseSource expected)
    {
        var arranged = await PendingAsync(Without(WhatsAppAssistantActionKind.Handoff));
        var replies = WhatsAppAssistantAcceptanceFixture.CreateReply(arranged.Host, arranged.Agents, arranged.History);
        var contact = arranged.Host.Context.Contact;
        var row = Assert.Single(arranged.Host.Requests.Rows);

        await (what switch
        {
            "offer" => replies.HandOffOfferLimitAsync(contact, row, Ct),
            "load" => replies.HandOffLoadAsync(contact, row, WhatsAppConversationalLoadTurnPolicy.LimitCode, Ct),
            _ => replies.AnswerEngineFailureAsync(contact, row, null, Ct),
        });

        var record = Record(Assert.Single(arranged.Host.Conversation.Outgoing));
        Assert.Equal((WhatsAppAssistantActionKind.ExactText, expected), (record.Kind, record.CaseSource));
    }

    private static (AssistantCapabilityReference, AssistantCapabilityPayload)[] WithSupport(string other, bool supportFirst)
    {
        (AssistantCapabilityReference, AssistantCapabilityPayload) support = (SupportCapability, SupportPayload), second = other switch
        {
            "person" => (ReplyV2, Requested),
            "draft" => (DraftV2, WithoutCase("Abrimos de 9 a 18.")),
            "cannotHelp" => (ReplyV2, CannotHelp),
            "form" => (Registration, FormPayload),
            "blockedTopic" => (ReplyV2, BlockedTopic),
            _ => (ReplyV2, ExactHours),
        };
        return supportFirst ? [support, second] : [second, support];
    }

    private static async Task<(Arranged Arranged, AssistantChannelContext Context)> SupportAsync(bool can, WhatsAppAssistantAgentRow? agent = null)
    {
        var arranged = await BuildAsync(agent);
        var context = arranged.Host.Context;
        context.Agents.Agent = arranged.Agents.Agent;
        context.Support.Installed = true;
        if (can) context.Support.Requesters.Add(context.Subject.Id);
        context.Clock.Advance(WhatsAppAssistantReplyPolicy.BurstQuiet);
        var work = (await arranged.Dispatch.PrepareAsync(context.Contact.Id, Ct)).Value!;
        return (arranged with { RequestId = work.RequestId }, work.Operation!.Context);
    }
}
