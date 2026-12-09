using ArquitecturaBase.Domain.Common;

namespace ArquitecturaBase.Domain.Modules.BusinessForms;

public enum BusinessFormCatalogReferenceKind : short
{
    FieldIdentity = 0,
    FormDraft = 1,
    FormVersion = 2,
    RuleSet = 3,
    SuggestionSet = 4,
    CatalogField = 5,
    CatalogItemValue = 6,
    PersonAttribute = 7,
    PersonData = 8,
    FormRecord = 9,
    FormRecordReference = 10,
    FormRecordCatalogField = 11,
    FormRecordValue = 12,
}

/// <summary>Índice técnico de referencias derivado de la fila dueña en la misma transacción.</summary>
public sealed class BusinessFormCatalogReference : Entity
{
    private BusinessFormCatalogReference() { }

    public Guid CatalogId { get; private set; }
    public BusinessFormCatalogReferenceKind TargetKind { get; private set; }
    public Guid TargetId { get; private set; }
    public Guid? SubTargetId { get; private set; }
    public Guid? CatalogFieldId { get; private set; }
    public Guid ReferenceId { get; private set; }
    public Guid? SubjectId { get; private set; }
    public bool CountsAsActiveUsage { get; private set; }
}
