namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;

/// <summary>`BusinessForms:CatalogFeedWorker`: whether the fed catalogs refresh in the background.</summary>
public sealed class FormCatalogFeedWorkerOptions
{
    public bool ProcessInBackground { get; set; } = true;
}
