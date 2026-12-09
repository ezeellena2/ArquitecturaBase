namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;

public sealed record FormCatalogSourceRow(Guid Id, string NameJson, string Kind, long Revision, bool IsActive,
    string? FiltersJson, string ValueType, string? FieldsJson, string? PresentationJson)
{
    public static FormCatalogSourceRow From(FormCatalogStoredRow catalog) => new(catalog.Id, catalog.NameJson, catalog.Kind,
        catalog.Revision, catalog.IsActive, catalog.FiltersJson, catalog.ValueType, catalog.FieldsJson, catalog.PresentationJson);

    public override string ToString() => "FormCatalogSourceRow { Content = [REDACTED] }";
}
