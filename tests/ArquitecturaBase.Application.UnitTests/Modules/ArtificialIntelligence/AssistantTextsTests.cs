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
    [InlineData("es", "dd/MM/yyyy", "1.234,5", "identificadores", "día ni año")]
    [InlineData("en", "MM/dd/yyyy", "1,234.5", "identifiers", "day or year")]
    public void New_instructions_format_only_known_dates_and_quantities(
        string culture, string date, string number, string identifiers, string missing)
    {
        foreach (var key in new[] { "Prompt.SystemV3", "Prompt.CapabilitiesV2" })
        {
            var system = AssistantTexts.Prompt(key, culture);
            foreach (var rule in new[] { date, number, identifiers, missing })
                Assert.Contains(rule, system, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("es", "Empezá por el resultado", "filtros y el período", "sin jerga técnica", "parcial", "sin filas",
        "Sólo informá cero si el resultado lo confirma", "repregunta", "volvé a consultar", "una sola pregunta", "códigos exactos")]
    [InlineData("en", "Lead with the result", "filters and time period", "Avoid technical jargon", "partial", "no rows",
        "Report zero only if the result confirms it", "follow-up", "query again", "one question", "exact source codes")]
    public void Personal_answers_explain_scope_and_distinguish_incomplete_empty_and_ambiguous_results(string culture, params string[] rules)
    {
        var prompt = AssistantTexts.Prompt("Prompt.BusinessQueryV2", culture);
        foreach (var rule in rules)
            Assert.Contains(rule, prompt, StringComparison.Ordinal);
    }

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
