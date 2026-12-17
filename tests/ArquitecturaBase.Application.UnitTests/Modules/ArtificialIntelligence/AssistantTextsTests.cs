using System.Globalization;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Resources;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

/// <summary>
/// B4: an instruction for the model that is missing from the texts throws, so a renamed key never reaches the model as the text
/// of a failure. A failure code keeps its fallback.
/// </summary>
public sealed class AssistantTextsTests
{
    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    public void A_missing_instruction_throws_instead_of_reaching_the_model_as_a_failure_text(string culture) =>
        Assert.Throws<InvalidOperationException>(() => AssistantTexts.Prompt("Prompt.Missing", culture));

    [Theory]
    [InlineData("es")]
    [InlineData("en")]
    public void An_instruction_is_read_in_the_turn_language(string culture) => Assert.Equal(
        AssistantTexts.Manager.GetString("Prompt.SystemV2", CultureInfo.GetCultureInfo(culture)), AssistantTexts.Prompt("Prompt.SystemV2", culture));

    [Fact]
    public void A_failure_code_without_its_text_keeps_the_provider_unavailable_text() =>
        Assert.Equal(AssistantTexts.Get("Ai.Assistant.ProviderUnavailable"), AssistantTexts.Get("Ai.Assistant.Missing", "es"));

    [Theory]
    [InlineData("es", "no atribuyas")]
    [InlineData("en", "do not attribute")]
    public void Missing_tools_do_not_prove_a_permission_denial(string culture, string instruction) =>
        Assert.Contains(instruction, AssistantTexts.Prompt("Prompt.SystemV2", culture), StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("es", "texto plano", "Markdown")]
    [InlineData("en", "plain text", "Markdown")]
    public void Home_v2_instructions_require_plain_text_without_markdown(string culture, string plainText, string markdown)
    {
        var system = AssistantTexts.Prompt("Prompt.SystemV2", culture);
        var terminal = AssistantTexts.Prompt("Prompt.TerminalAnswerV2Description", culture);

        Assert.Contains(plainText, system, StringComparison.Ordinal);
        Assert.Contains(markdown, system, StringComparison.Ordinal);
        Assert.Contains(plainText, terminal, StringComparison.Ordinal);
        Assert.Contains(markdown, terminal, StringComparison.Ordinal);
    }
}
