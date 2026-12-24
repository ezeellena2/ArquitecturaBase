using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Reports;

public static class ReportErrors
{
    public static readonly Error NotFound = Error.NotFound("Reports.Report.NotFound", "The report does not exist in this installation.");
    public static readonly Error RecordNotFound = Error.NotFound("Reports.Record.NotFound", "The record is not in the list that was asked for.");
    public static readonly Error Forbidden = Error.Forbidden("Reports.Report.Forbidden", "The account cannot see or export this report.");
    public static readonly Error RequestInvalid = Error.Validation("Reports.Report.RequestInvalid", "A filter, the order, a column or the file does not belong to the report.");
    public static readonly Error TooManyRecords = Error.Validation("Reports.Report.TooManyRecords", "The report has more records than its screen or its file takes.");
    public static readonly Error TooManyRows = Error.Validation("Reports.Report.TooManyRows", "An Excel cannot exceed one hundred thousand rows.");
    public static readonly Error Empty = Error.Validation("Reports.Report.Empty", "There are no records to export.");
    public static readonly Error BudgetExceeded = Error.Validation("Reports.Report.BudgetExceeded", "The report exceeded its processing budget.");
}
