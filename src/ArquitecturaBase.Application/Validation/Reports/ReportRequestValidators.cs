using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Application.Resources;
using FluentValidation;

namespace ArquitecturaBase.Application.Validation.Reports;

/// <summary>
/// The shape of what a report is asked for: how many filters and options, and how long. Whether they belong to the report is for its
/// source, which has its sheet.
/// </summary>
internal abstract class ReportFilterRequestValidator<TRequest> : AbstractValidator<TRequest>
    where TRequest : IReportFilterRequest
{
    private const int MaximumFilters = 30;
    private const int MaximumValueLength = 200;

    protected ReportFilterRequestValidator()
    {
        RuleFor(request => request.Filters)
            .Must((_, filters, context) =>
            {
                context.MessageFormatter.AppendArgument("Max", ValidationRules.MaxFilterValues);
                return filters.Count <= MaximumFilters && filters.Values.All(values => values.Count <= ValidationRules.MaxFilterValues
                    && values.All(value => !string.IsNullOrWhiteSpace(value) && value.Length <= MaximumValueLength) && values.Distinct(StringComparer.Ordinal).Count() == values.Count);
            })
            .WithMessage(_ => ValidationMessages.FilterValuesInvalid);
        RuleFor(request => request.Tab).MaxLength(MaximumValueLength);
        RuleFor(request => request.Search).MaxLength(PagedRequest.MaxSearchLength);
        RuleFor(request => request.Sort).MaxLength(MaximumValueLength);
    }
}

internal sealed class SearchReportRequestValidator : ReportFilterRequestValidator<SearchReportRequest>
{
    public SearchReportRequestValidator()
    {
        RuleFor(request => request.Page).InclusiveBetween(1, PagedRequest.MaxPage).WithMessage(_ => ValidationMessages.PageInvalid);
        RuleFor(request => request.PageSize).InclusiveBetween(1, PagedRequest.MaxPageSize).WithMessage(_ => ValidationMessages.PageSizeInvalid);
    }
}

internal sealed class OpenReportRecordRequestValidator : ReportFilterRequestValidator<OpenReportRecordRequest>
{
    /// <summary>The key of a record can join several of its data.</summary>
    private const int MaximumKeyLength = 1_000;

    public OpenReportRecordRequestValidator() => RuleFor(request => request.Record).Required().MaxLength(MaximumKeyLength);
}

internal sealed class ExportReportRequestValidator : ReportFilterRequestValidator<ExportReportRequest>;
