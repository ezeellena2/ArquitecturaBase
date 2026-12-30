using ArquitecturaBase.Application.Models.Assistant;

namespace ArquitecturaBase.Application.Models.StructuredData;

/// <summary>Published sequences for an existing capture or prepared file. References confer no access or execution.</summary>
public static class StructuredContinuation
{
    public const int Version = 1;
    public const string DocumentCandidatesId = "forms.documents.candidates";
    public const string DocumentEntryId = "forms.documents.propose-entry";
    public const string SpreadsheetRowsId = "forms.documents.propose-rows";
    public const string SuggestionCandidatesId = "forms.suggestion-candidates";
    public const string SuggestionId = "forms.propose-suggestion";

    private static readonly AssistantCapabilityReference Candidates = new(DocumentCandidatesId, Version);
    public static IReadOnlyList<AssistantCapabilityReference> Document { get; } = [Candidates, new(DocumentEntryId, Version)];
    public static IReadOnlyList<AssistantCapabilityReference> Spreadsheet { get; } = [Candidates, new(SpreadsheetRowsId, Version)];
    public static IReadOnlyList<AssistantCapabilityReference> Suggestions { get; } =
        [new(SuggestionCandidatesId, Version), new(SuggestionId, Version)];
}
