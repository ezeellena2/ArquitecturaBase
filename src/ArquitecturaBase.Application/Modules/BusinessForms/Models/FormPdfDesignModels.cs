using System.Text.Json.Serialization;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;

public sealed record SaveFormPdfDesignRequest(long? ExpectedRevision, FormPdfDesign? Design)
{ public override string ToString() => "SaveFormPdfDesignRequest { Content = [REDACTED] }"; }
public sealed record PreviewFormPdfDesignRequest(FormPdfDesign? Design, string? Culture)
{ public override string ToString() => "PreviewFormPdfDesignRequest { Content = [REDACTED] }"; }
public sealed record FormPdfDesignResponse(Guid? Id, Guid DefinitionId, long Revision, string OriginalCulture,
    FormPdfDesign Design, DateTime? CreatedAtUtc, FormAuthorResponse? Author)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FormPdfEditorOptions? Editor { get; init; }
    public override string ToString() => "FormPdfDesignResponse { Content = [REDACTED] }";
}
public sealed record FormPdfEditorOptions(IReadOnlyDictionary<string, string> Name, IReadOnlyList<FormPdfEditorQuestion> Questions)
{ public override string ToString() => "FormPdfEditorOptions { Content = [REDACTED] }"; }
public sealed record FormPdfEditorQuestion(Guid FieldId, IReadOnlyDictionary<string, string> Label)
{ public override string ToString() => "FormPdfEditorQuestion { Content = [REDACTED] }"; }
public sealed record FormPdfDesignStoredRow(Guid Id, Guid DefinitionId, long Revision, string OriginalCulture,
    string DesignJson, DateTime CreatedAtUtc, FormAuthorResponse? Author)
{ public override string ToString() => "FormPdfDesignStoredRow { Content = [REDACTED] }"; }
public sealed record FormPdfDocumentRow(Guid Id, Guid RecordId, string Culture, string Name, string StorageKey)
{ public override string ToString() => "FormPdfDocumentRow { Content = [REDACTED] }"; }
public sealed record FormPdfContentResponse(Stream Content, string Name, string Culture)
{ public override string ToString() => "FormPdfContentResponse { Content = [REDACTED] }"; }
