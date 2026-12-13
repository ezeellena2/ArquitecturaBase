using System.Text.RegularExpressions;

namespace ArquitecturaBase.ArchitectureTests.Modules.BusinessForms;

/// <summary>
/// ADR 0037: the prefill, the suggestions, the documents and the capture ask the handlers and the proposability rule; they keep no list of
/// types of their own. Each exception says why it stays, and one that matches nothing fails, so the list only shrinks.
/// </summary>
public sealed partial class FormAnswerTypeListTests
{
    private const string Types = "(?:shortText|longText|decimal|date|boolean|choice|group|photo|document|multiChoice|location)";

    [GeneratedRegex($"\"{Types}\"(?:\\s*(?:,|\\bor\\b|:\\s*case)\\s*\"{Types}\")+")]
    private static partial Regex TypeList();

    [GeneratedRegex("^(FormAssistant|FormSuggestion|FormDocument|FormReceivedDocument|FormRecordAnswer|FormRecordCaptureOrigin|FormRecordRepetition|BusinessFormRecordRecorder)")]
    private static partial Regex Scope();

    private static readonly (string File, string List, string Reason)[] Exceptions =
    [
        ("FormAssistantCapabilityCodec", "\"shortText\", \"longText\", \"decimal\", \"date\", \"boolean\", \"choice\"", "handwritten schema of a versioned capability (ADR 0037, point 7)"),
        ("FormAssistantCapabilityCodec", "\"shortText\" or \"longText\"", "validation of that handwritten schema"),
        ("FormDocumentCapabilityCodec", "\"shortText\", \"longText\", \"decimal\", \"date\", \"boolean\", \"choice\"", "handwritten schema of a versioned capability"),
        ("FormDocumentCapabilityCodec", "\"shortText\" or \"longText\"", "validation of that handwritten schema"),
        ("FormSuggestionAssistantCapabilityCodec", "\"shortText\", \"longText\", \"decimal\", \"date\", \"boolean\", \"choice\"", "handwritten schema of a versioned capability"),
        ("FormDocumentFormPolicy", "\"shortText\" or \"longText\"", "only a text shows its limit to the model"),
        ("FormDocumentProposalPolicy", "\"shortText\" or \"longText\"", "only a free text is the operation number the inbox searches"),
        ("FormDocumentProposalPolicy", "\"shortText\" or \"longText\" or \"decimal\" or \"date\"", "what a duplicate key of a standard can compare"),
        ("FormDocumentRowPolicy", "\"shortText\": case \"longText\"", "a cell of a spreadsheet is read by type, not as a canonical value"),
        ("FormDocumentRowPolicy", "\"decimal\": case \"date\"", "a cell of a spreadsheet is read by type, not as a canonical value"),
        ("FormRecordAnswerPolicy", "\"photo\" or \"document\"", "files are not answers of the capture"),
        ("FormRecordAnswerPolicy", "\"shortText\": case \"longText\"", "the capture still parses each type (stage 2 removes it)"),
        ("FormRecordAnswerPolicy", "\"shortText\" or \"longText\"", "how ValuesJson keeps each type"),
        ("FormRecordRepetitionPolicy", "\"shortText\" or \"longText\" or \"decimal\" or \"date\"", "what a duplicate key of a standard can compare"),
        ("FormSuggestionMappingPolicy", "\"shortText\" or \"longText\"", "only a text takes the number of the response"),
        ("FormSuggestionMappingPolicy", "\"shortText\" or \"longText\" or \"date\" or \"choice\"", "how a stored answer of each type is read from ValuesJson"),
        ("FormSuggestionPolicy", "\"shortText\" or \"longText\"", "only a text takes the number of the response"),
    ];

    [Fact]
    public void The_files_of_the_proposal_and_the_capture_keep_no_list_of_types_beyond_the_exceptions()
    {
        var folder = Path.Combine(SolutionRoot.FullPath, "src", "ArquitecturaBase.Application", "Modules", "BusinessForms");
        var found = Directory.EnumerateFiles(Path.Combine(folder, "Services"), "*.cs")
            .Concat(Directory.EnumerateFiles(Path.Combine(folder, "Channels"), "*.cs"))
            .Select(path => (Name: Path.GetFileNameWithoutExtension(path).Split('.')[0], Path: path))
            .Where(file => Scope().IsMatch(file.Name))
            .SelectMany(file => TypeList().Matches(File.ReadAllText(file.Path))
                .Select(match => $"{file.Name}: {Regex.Replace(match.Value, @"\s+", " ")}"))
            .Order(StringComparer.Ordinal).ToArray();

        Assert.Equal(Exceptions.Select(exception => $"{exception.File}: {exception.List}").Order(StringComparer.Ordinal), found);
    }
}
