using ArquitecturaBase.Application.Interfaces.Integrations.Documents;
using ArquitecturaBase.Infrastructure.Documents.Pdf.Reports;
using ArquitecturaBase.Infrastructure.Documents.Workbooks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Infrastructure.Documents;

internal static class DocumentsRegistration
{
    /// <summary>The engines of Excel and PDF, for the core and for any module (ADR 0055).</summary>
    public static IServiceCollection AddDocuments(this IServiceCollection services)
    {
        services.TryAddSingleton<IWorkbookWriter, ClosedXmlWorkbookWriter>();
        services.TryAddSingleton<IReportPdfRenderer, SkiaReportPdfRenderer>();
        return services;
    }
}
