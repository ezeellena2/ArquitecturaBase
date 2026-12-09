namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;

/// <summary>One question with its Manual catalog and the containment already resolved for the person who answered.</summary>
public sealed record FormEntryManualOptionProbe(Guid FieldId, Guid CatalogId, string? Containment, int MinimumSelected,
    Guid? DefaultOptionId, IReadOnlyList<FormEntryManualPresentationSource> PresentationSources)
{
    public override string ToString() => "FormEntryManualOptionProbe { Content = [REDACTED] }";
}

/// <summary>An active catalog field used to present an option, with the catalog its value names.</summary>
public sealed record FormEntryManualPresentationSource(Guid CatalogFieldId, Guid SourceCatalogId);

/// <summary>The requested saved options of a question and the field it groups by. A text group has no source catalog.</summary>
public sealed record FormEntrySavedGroupProbe(Guid FieldId, Guid CatalogId, Guid GroupByFieldId, Guid? GroupSourceCatalogId,
    IReadOnlyCollection<Guid> ItemIds);

/// <summary>The count stops at the greater of two and the minimum. When the minimum is met, Option is the sole match or the eligible default.</summary>
public sealed record FormEntryManualOptionRow(Guid FieldId, int CappedCount, FormCatalogStoredItemRow? Option,
    IReadOnlyList<FormCatalogStoredItemRow> PresentationItems)
{
    public override string ToString() => "FormEntryManualOptionRow { Content = [REDACTED] }";
}

/// <summary>The group value of an existing saved option, also when it or its label is inactive.</summary>
public sealed record FormEntrySavedGroupRow(Guid FieldId, Guid ItemId, string? GroupValue, FormCatalogStoredItemRow? GroupSourceItem)
{
    public override string ToString() => "FormEntrySavedGroupRow { Content = [REDACTED] }";
}

public sealed record FormEntryManualCatalogBatchRow(IReadOnlyList<FormEntryManualOptionRow> Options, IReadOnlyList<FormEntrySavedGroupRow> SavedGroups)
{
    public override string ToString() => "FormEntryManualCatalogBatchRow { Content = [REDACTED] }";
}
