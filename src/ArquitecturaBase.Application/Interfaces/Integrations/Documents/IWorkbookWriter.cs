using ArquitecturaBase.Application.Models.Documents;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Integrations.Documents;

/// <summary>Writes an Excel workbook with typed cells; a text is always literal and never becomes a formula.</summary>
public interface IWorkbookWriter
{
    byte[] Write(WorkbookRequest request, CancellationToken cancellationToken);

    /// <summary>One sheet, row by row, in a temporary file that is deleted when the returned stream closes.</summary>
    Task<Result<Stream>> WriteStreamAsync(WorkbookStreamSheet sheet, CancellationToken cancellationToken);
}
