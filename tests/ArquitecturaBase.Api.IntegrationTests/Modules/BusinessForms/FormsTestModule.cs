using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Migrations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
namespace ArquitecturaBase.Api.IntegrationTests.Modules.BusinessForms;
internal sealed class FormsTestModule : IApiTestModule
{
    public async Task ConfigureSchemaAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        // ExecuteSqlRaw treats PostgreSQL JSON paths such as {0} as composite-format placeholders.
        foreach (var sql in new[] { FormCatalogReferenceSql.Up, FormCatalogResponseCountSql.Up })
            await db.Database.ExecuteSqlRawAsync(sql.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal),
                cancellationToken);
    }

    // El menú dibuja el árbol de carpetas entero.
    public IReadOnlyCollection<string> WholeTables => ["FormFolders"];

    // AB-346: aprobaciones por quien corrigió o revisó, diseños activos y catálogos.
    public IReadOnlyCollection<string> KnownUnindexedReads =>
    [
        "/api/forms/approvals → BusinessFormRecords", "/api/forms/approvals → FormReceivedDocuments",
        "/api/forms/approvals/count → BusinessFormRecords", "/api/forms/approvals/count → FormReceivedDocuments",
        "/api/forms/definitions → BusinessFormRecords", "/api/forms/definitions → FormReceivedDocuments",
        "/api/forms/overview → BusinessFormRecords", "/api/forms/overview → FormReceivedDocuments",
        "/api/forms/definitions → FormDefinitions", "/api/forms/definitions/facets → FormDefinitions",
        "/api/forms/folders/form-choices → FormDefinitions", "/api/forms/catalogs → BusinessFormCatalogs",
    ];

    public IReadOnlyCollection<string> Routes => [
        "GET /api/forms/recipient-samples", "POST /api/forms/definitions/{id:guid}/recipient-previews", "POST /api/forms/recipient-maximums",
        "GET /api/forms/person-attributes", "POST /api/forms/person-attributes", "PUT /api/forms/person-attributes/{id:guid}",
        "GET /api/forms/person-attributes/{id:guid}/options", "GET /api/forms/person-data", "GET /api/forms/person-data/{userid:guid}", "PUT /api/forms/person-data/{userid:guid}",
        "GET /api/forms/person-data/missing",
        "DELETE /api/forms/definitions/{id:guid}",
        "GET /api/forms/definitions/{id:guid}/deactivation", "POST /api/forms/definitions/{id:guid}/deactivation",
        "GET /api/forms/missing-requests", "POST /api/forms/missing-requests/{id:guid}/review", "POST /api/forms/missing-requests/{id:guid}/discard",
        "GET /api/forms/definitions/{id:guid}/pdf-design", "POST /api/forms/definitions/{id:guid}/pdf-design", "POST /api/forms/definitions/{id:guid}/pdf-design/preview",
        "GET /api/forms/records/{recordid:guid}/documents/{documentid:guid}/content",
        "GET /api/forms/overview", "GET /api/forms/approvals", "GET /api/forms/approvals/count", "GET /api/forms/settings", "PUT /api/forms/settings",
        "GET /api/forms/entries/{definitionid:guid}", "GET /api/forms/entries/{definitionid:guid}/versions/{versionid:guid}/questions/{fieldid:guid}/options", "POST /api/forms/entries/{definitionid:guid}", "POST /api/forms/entries/{definitionid:guid}/issue-preview", "GET /api/forms/catalogs/{id:guid}/lookup", "POST /api/forms/catalogs/{id:guid}/lookup", "GET /api/forms/entries/{definitionid:guid}/records/{recordid:guid}", "GET /api/forms/entries/{definitionid:guid}/records/{recordid:guid}/versions/{versionid:guid}/questions/{fieldid:guid}/options", "POST /api/forms/entries/{definitionid:guid}/records/{recordid:guid}", "POST /api/forms/definitions/{definitionid:guid}/records/{recordid:guid}/void",
        "GET /api/forms/entries/{definitionid:guid}/versions/{versionid:guid}/questions/{fieldid:guid}/groups", "GET /api/forms/entries/{definitionid:guid}/records/{recordid:guid}/versions/{versionid:guid}/questions/{fieldid:guid}/groups",
        "GET /api/forms/approvals/{id:guid}", "GET /api/forms/approvals/{id:guid}/continuation", "POST /api/forms/approvals/{id:guid}/decisions",
        "GET /api/forms/records/{recordid:guid}/workflow", "POST /api/forms/records/{recordid:guid}/actions/{runid:guid}/confirmation", "POST /api/forms/records/{recordid:guid}/actions/{runid:guid}/retry", "POST /api/forms/records/{recordid:guid}/actions/{runid:guid}/consult", "POST /api/forms/records/{recordid:guid}/actions/{runid:guid}/review",
        "POST /api/forms/records/{recordid:guid}/actions/{runid:guid}/recipients/{recipientuserid:guid}/retry",
        "GET /api/forms/definitions/{id:guid}/suggestions", "POST /api/forms/definitions/{id:guid}/suggestions",
        "GET /api/forms/definitions/{id:guid}/suggestions/revisions", "GET /api/forms/definitions/{id:guid}/suggestions/revisions/{revision:long}", "GET /api/forms/definitions/{id:guid}/suggestions/options",
        "GET /api/forms/definitions/{id:guid}/suggestions/options/{fieldid:guid}",
        "GET /api/forms/definitions/{id:guid}/rules", "POST /api/forms/definitions/{id:guid}/rules",
        "GET /api/forms/definitions/{id:guid}/rules/revisions", "GET /api/forms/definitions/{id:guid}/rules/revisions/{revision:long}", "GET /api/forms/definitions/{id:guid}/rules/options",
        "GET /api/forms/definitions/{id:guid}/rules/options/{fieldid:guid}",
        "POST /api/forms/definitions/{id:guid}/records/export", "GET /api/forms/definitions/{id:guid}/records", "POST /api/forms/definitions/{id:guid}/records/search",
        "POST /api/forms/definitions/{definitionid:guid}/records/{recordid:guid}/navigation",
        "GET /api/forms/definitions/{id:guid}/document-reading",
        "POST /api/forms/definitions/{id:guid}/dashboard/search",
        "POST /api/forms/documents/search", "GET /api/forms/documents/counts", "GET /api/forms/documents/{id:guid}", "GET /api/forms/documents/{id:guid}/file",
        "POST /api/forms/documents/{id:guid}/discard", "POST /api/forms/documents/{id:guid}/reopen", "PUT /api/forms/documents/{id:guid}/form",
        "GET /api/forms/documents/{id:guid}/extraction", "POST /api/forms/documents/{id:guid}/options", "POST /api/forms/documents/{id:guid}/records",
        "POST /api/forms/documents/form-proposals", "GET /api/forms/documents/form-proposals/{requestid:guid}", "POST /api/forms/definitions/document-proposals",
        "POST /api/forms/definitions/{id:guid}/records/filter-counts/search", "POST /api/forms/definitions/{id:guid}/records/filter-options/search",
        "GET /api/forms/records/{id:guid}", "GET /api/forms/definitions", "GET /api/forms/definitions/facets",
        "GET /api/forms/definitions/{id:guid}", "POST /api/forms/definitions", "PUT /api/forms/definitions/{id:guid}/draft", "GET /api/forms/draft-changes/{requestid:guid}", "POST /api/forms/definitions/{id:guid}/publication-checks", "POST /api/forms/definitions/{id:guid}/publications",
        "GET /api/forms/definitions/{id:guid}/publications/{requestid:guid}", "POST /api/forms/definitions/{id:guid}/publications/{requestid:guid}/discard", "GET /api/forms/definitions/{id:guid}/versions/{versionid:guid}/preview",
        "GET /api/forms/records/{recordid:guid}/files/{fileid:guid}/thumbnail", "GET /api/forms/records/{recordid:guid}/files/{fileid:guid}/content",
        "POST /api/forms/catalogs/{id:guid}/proposal/approve", "POST /api/forms/catalogs/{id:guid}/proposal/discard",
        "POST /api/forms/definitions/assistant-proposals", "GET /api/forms/definitions/assistant-proposals/{proposalid:guid}",
        "POST /api/forms/catalogs/assistant-proposals", "GET /api/forms/catalogs/assistant-proposals/{proposalid:guid}",
        "POST /api/forms/catalogs/{id:guid}/import-previews", "POST /api/forms/catalogs/{id:guid}/imports", "GET /api/forms/catalogs/{id:guid}/export",
        "POST /api/forms/catalogs/{id:guid}/assistant-import-previews", "POST /api/forms/catalogs/{id:guid}/assistant-imports",
        "GET /api/forms/catalogs/{id:guid}/assistant-import",
        "GET /api/forms/catalogs", "GET /api/forms/catalogs/{id:guid}", "GET /api/forms/catalogs/{id:guid}/items", "POST /api/forms/catalogs", "PUT /api/forms/catalogs/{id:guid}", "DELETE /api/forms/catalogs/{id:guid}",
        "POST /api/forms/catalogs/{id:guid}/presentation-checks",
        "GET /api/forms/catalog-filter-options", "POST /api/forms/catalog-previews", "POST /api/forms/catalogs/filters", "PUT /api/forms/catalogs/{id:guid}/filters",
        "GET /api/forms/library", "POST /api/forms/library/{key}/copies",
        "GET /api/forms/folders", "POST /api/forms/folders", "PUT /api/forms/folders/{id:guid}", "DELETE /api/forms/folders/{id:guid}",
        "GET /api/forms/folders/{id:guid}/deletion", "GET /api/forms/menu",
        "GET /api/forms/folders/{id:guid}/forms", "PUT /api/forms/folders/{id:guid}/forms", "GET /api/forms/folders/form-choices",
        "GET /api/forms/definitions/{id:guid}/folders", "PUT /api/forms/definitions/{id:guid}/folders",
        "GET /api/forms/catalogs/{id:guid}/folders", "PUT /api/forms/catalogs/{id:guid}/folders"];
    public void ConfigureSettings(IWebHostBuilder builder) =>
        builder
            .UseSetting("BusinessForms:PublicationWorker:ProcessInBackground", "false")
            .UseSetting("BusinessForms:ActionWorker:ProcessInBackground", "false")
            .UseSetting("BusinessForms:DocumentRereadWorker:ProcessInBackground", "false");

    public void EnableBackgroundProcessing(IWebHostBuilder builder) =>
        builder
            .UseSetting("BusinessForms:PublicationWorker:ProcessInBackground", "true")
            .UseSetting("BusinessForms:ActionWorker:ProcessInBackground", "true")
            .UseSetting("BusinessForms:DocumentRereadWorker:ProcessInBackground", "true");
    public void ConfigureServices(ApiFactory factory, IServiceCollection services)
    {
        services.Configure<ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers.FormActionWorkerOptions>(options => options.ProcessInBackground = false);
        services.Configure<ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers.FormCatalogFeedWorkerOptions>(options => options.ProcessInBackground = false);
        services.Configure<ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers.FormDocumentRereadWorkerOptions>(options => options.ProcessInBackground = false);
        services.AddSingleton<IStructuredFormPublicationDriver, StructuredFormPublicationDriver>();
        services.AddSingleton<ArquitecturaBase.Application.Interfaces.Channels.IStructuredFormStandardSource, TestFormStandardSource>();
    }
}
