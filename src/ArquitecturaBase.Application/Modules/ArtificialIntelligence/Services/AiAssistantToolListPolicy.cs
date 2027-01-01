using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Resources;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiAssistantToolListPolicy(AiAssistantCapabilityCatalogPolicy capabilities)
{
    private const string AnswerSchema = "{\"type\":\"object\",\"properties\":{\"kind\":{\"type\":\"string\",\"enum\":[\"answer\",\"clarification\",\"unsupported\"]},\"text\":{\"type\":\"string\"},\"evidenceIds\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}}},\"required\":[\"kind\",\"text\",\"evidenceIds\"],\"additionalProperties\":false}";
    private const string AnswerSchemaV2 = "{\"type\":\"object\",\"properties\":{\"kind\":{\"type\":\"string\",\"enum\":[\"answer\",\"clarification\",\"unsupported\",\"proposal\"]},\"text\":{\"type\":\"string\"},\"evidenceIds\":{\"type\":\"array\",\"items\":{\"type\":\"string\"}},\"proposalId\":{\"type\":[\"string\",\"null\"]}},\"required\":[\"kind\",\"text\",\"evidenceIds\",\"proposalId\"],\"additionalProperties\":false}";
    private const string ReadOnlyAnswerSchemaV2 = """{"type":"object","properties":{"kind":{"type":"string","enum":["answer","clarification","unsupported"]},"text":{"type":"string"},"evidenceIds":{"type":"array","items":{"type":"string"}},"proposalId":{"type":"null"}},"required":["kind","text","evidenceIds","proposalId"],"additionalProperties":false}""";

    internal static LlmToolDefinition ReadOnlyAnswer(LlmToolDefinition tool, string culture) =>
        tool with { Description = AssistantTexts.Prompt("Prompt.TerminalExternalAnswerDescription", culture), ParametersJson = ReadOnlyAnswerSchemaV2 };

    // Both blocks belong to the same seal, even if the channel withdraws the read between calls.
    private static (string System, string PersonalRead) Instructions(AiAssistantExecutionProfileSnapshot profile) =>
        (profile.InstructionsId, profile.InstructionsVersion) switch
        {
            ("home-system", 1) => ("Prompt.SystemV1", "Prompt.BusinessQuery"),
            ("home-system", 2) => ("Prompt.SystemV2", "Prompt.BusinessQuery"),
            ("home-system", 3) => ("Prompt.SystemV3", "Prompt.BusinessQueryV2"),
            ("capabilities-v1", 1) => ("Prompt.CapabilitiesV1", "Prompt.BusinessQuery"),
            ("capabilities-v1", 2) => ("Prompt.CapabilitiesV2", "Prompt.BusinessQueryV2"),
            _ => throw new InvalidOperationException("Unknown assistant instructions."),
        };

    internal static string PersonalReadInstructions(AiAssistantExecutionProfileSnapshot profile) =>
        "\n\n" + AssistantTexts.Prompt(Instructions(profile).PersonalRead, profile.ChannelContext.Culture);

    // The functions the model receives, in order, and the instructions that go with them.
    public async Task<ToolList> ListAsync(AiAssistantTurnRow turn, AiAssistantExecutionProfileSnapshot profile,
        AiAssistantCapabilityCatalogResponse offered, bool inheritedPrivateContext, CancellationToken cancellationToken)
    {
        const string proposalSchema = "{\"type\":\"object\",\"properties\":{\"proposalId\":{\"type\":\"string\"}},\"required\":[\"proposalId\"],\"additionalProperties\":false}";
        const string proposalsSchema = "{\"type\":\"object\",\"properties\":{\"proposalIds\":{\"type\":\"array\",\"items\":{\"type\":\"string\"},\"minItems\":1,\"maxItems\":3}},\"required\":[\"proposalIds\"],\"additionalProperties\":false}";
        var tools = offered.Capabilities.Where(definition => !definition.ExternalToolFamily)
            .Select(d => new LlmToolDefinition(d.Id, d.Description, d.InputSchemaJson)).ToList();
        foreach (var terminal in offered.Terminals)
            tools.Add(terminal switch
            {
                { Id: "assistant_answer", Version: 2 } => new("assistant_answer", AssistantTexts.Prompt("Prompt.TerminalAnswerV2Description", turn.Culture), AnswerSchemaV2),
                { Id: "assistant_answer" } => new("assistant_answer", AssistantTexts.Prompt("Prompt.TerminalAnswerDescription", turn.Culture), AnswerSchema),
                { Id: "assistant_proposal", Version: 2 } => new("assistant_proposal", AssistantTexts.Prompt("Prompt.TerminalProposalV2Description", turn.Culture), proposalsSchema),
                _ => new("assistant_proposal", AssistantTexts.Prompt("Prompt.TerminalProposalDescription", turn.Culture), proposalSchema),
            });
        var system = AssistantTexts.Prompt(Instructions(profile).System, turn.Culture);
        // Internal follow-ups keep their history, but a model that sees private prior data cannot issue an external call.
        IReadOnlyList<AssistantExternalToolOffer> externalTools = !inheritedPrivateContext && profile.ExternalTools is { Count: > 0 } approved
            ? await capabilities.ListExternalToolsAsync(profile.ChannelContext, offered, approved, cancellationToken) : [];
        if (externalTools.Count > 0)
        {
            tools.AddRange(externalTools.Select(offer => new LlmToolDefinition(offer.Name, offer.Description, offer.InputSchemaJson)
                { ValidatedByOwner = true }));
            system += "\n\n" + AssistantTexts.Prompt("Prompt.ExternalToolResults", turn.Culture);
        }
        if (tools.Any(tool => tool.Name == AssistantReadProposal.Reference.Id))
        {
            if (await capabilities.AllowsPersonalReadAsync(profile.ChannelContext, cancellationToken))
                system += PersonalReadInstructions(profile);
            else tools.RemoveAll(tool => tool.Name == AssistantReadProposal.Reference.Id);
        }
        return new ToolList(tools, system, externalTools);
    }

    internal sealed record ToolList(IReadOnlyList<LlmToolDefinition> Tools, string SystemPrompt, IReadOnlyList<AssistantExternalToolOffer> ExternalTools);
}
