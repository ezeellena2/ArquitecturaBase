using ArquitecturaBase.Application.Common.Pagination;

namespace ArquitecturaBase.Application.Models.StructuredData;

public sealed record ListStructuredFormsRequest : PagedRequest
{
    public static IReadOnlyCollection<string> SortableFields { get; } = Array.AsReadOnly<string>(["name"]);
    public override string ToString() => "ListStructuredFormsRequest { Search = [REDACTED] }";
}

/// <summary>
/// A form a channel can send. <see cref="DependentQuestion"/> is the label of its first question whose options depend on another
/// answer: a channel cannot ask it, so the form is loaded only in the app.
/// </summary>
public sealed record StructuredFormSelectionRow(Guid DefinitionId, Guid VersionId, long VersionNumber, string Prefix,
    IReadOnlyDictionary<string, string> Name, int QuestionCount, IReadOnlyDictionary<string, string> SubmitLabel,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool HasCatalogQuestions = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? DependentQuestion = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public long DefinitionRevision { get; init; }
    /// <summary>
    /// AB-338, E4: the version is loaded conversing, so a channel that converses starts a load with the proposal instead of sending its
    /// form; with both modes too. Omitted when false, so what was sealed before keeps its bytes.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Converses { get; init; }
    /// <summary>AB-338, E4: whether the version has a form of the channel (not conversation-only). Ignored in JSON to preserve sealed hashes.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool SendsChannelForm { get; init; } = true;
    /// <summary>The emoji of the form, current and not of the version. Omitted without one, so what was sealed before keeps its bytes.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }
    /// <summary>The name in that language as the channel writes it, with its emoji.</summary>
    public string Title(string culture) => StructuredFormTitle.With(Icon, Name[culture]);
    public override string ToString() => "StructuredFormSelectionRow { Presentation = [REDACTED] }";
}
