using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Models.SystemQueries;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed partial class AiAssistantEvidenceVerifier
{
    // A source choice has no business rows. Only a complete, offered identifier can explain digits.
    [GeneratedRegex(@"«(?<quoted>\d+)»|""(?<quoted>\d+)""|[\p{L}\p{Nd}_-]+")]
    private static partial Regex SourceTokens();

    internal static bool HasOnlySourceNumbers(string text, IReadOnlyList<string> codes)
    {
        foreach (Match token in SourceTokens().Matches(text))
        {
            if (!token.Value.Any(char.IsDigit)) continue;
            // An unquoted amount cannot be distinguished from a digits-only source code.
            if (token.Value.All(char.IsDigit)) return false;
            var code = token.Groups["quoted"] is { Success: true } quoted ? quoted.Value : token.Value;
            if (!codes.Contains(code, StringComparer.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    // A proposal answer explains the proposal it closes on: it needs that proposal, not evidence, and the card shows the data.
    public static Result Verify(AiAssistantAnswer? answer, IReadOnlyList<SystemQueryEvidence> evidences, bool closesOnProposal = false)
    {
        if (answer is null || answer.Kind is not ("answer" or "clarification" or "unsupported" or "proposal") ||
            answer.Kind == "proposal" != closesOnProposal ||
            string.IsNullOrWhiteSpace(answer.Text) || answer.Text.Length > 12000) return AiAssistantErrors.InvalidOutput;
        if (answer.EvidenceIds.Distinct().Count() != answer.EvidenceIds.Count || answer.EvidenceIds.Any(id => !evidences.Any(e => e.Id == id)))
            return AiAssistantErrors.InvalidOutput;
        if (evidences.Select(e => e.Id).Distinct().Count() != evidences.Count) return AiAssistantErrors.InvalidOutput;
        if (answer.Kind == "answer" && answer.EvidenceIds.Count == 0) return AiAssistantErrors.InvalidOutput;
        if (answer.Kind is "clarification" or "unsupported" && answer.Text.Any(char.IsDigit)) return AiAssistantErrors.InvalidOutput;
        return Result.Success();
    }
}
