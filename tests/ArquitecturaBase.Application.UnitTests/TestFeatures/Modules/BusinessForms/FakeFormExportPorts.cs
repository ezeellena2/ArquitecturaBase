using ArquitecturaBase.Application.Interfaces.Integrations.Documents;
using ArquitecturaBase.Application.Models.Documents;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
internal sealed class FakeFormWorkbookWriter : IWorkbookWriter
{
    public WorkbookRequest? Request { get; private set; }
    public Action? BeforeReturn { get; set; }
    public Stream? ReturnedStream { get; private set; }
    public byte[] Write(WorkbookRequest request, CancellationToken cancellationToken) { Request = request; BeforeReturn?.Invoke(); return [1]; }

    public async Task<Result<Stream>> WriteStreamAsync(WorkbookStreamSheet sheet, CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<WorkbookCell>>();
        var groups = new List<int>();
        await foreach (var row in sheet.Rows.WithCancellation(cancellationToken))
        {
            if (row.IsFailure) return row.Error;
            if (row.Value.GroupStart) groups.Add(rows.Count);
            rows.Add(row.Value.Cells);
        }
        Request = new([new(sheet.Headers, rows, sheet.Name, groups.Count == 0 ? null : groups, sheet.DateFormat, sheet.DateTimeFormat)]);
        BeforeReturn?.Invoke();
        ReturnedStream = new MemoryStream([1]);
        return Result.Success(ReturnedStream);
    }
}
