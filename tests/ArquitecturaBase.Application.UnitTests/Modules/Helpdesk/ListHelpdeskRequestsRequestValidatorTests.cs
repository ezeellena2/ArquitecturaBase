using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Validation;
using ArquitecturaBase.Application.Resources;
using FluentValidation.Results;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// La consulta de «Mis pedidos»: página, tamaño y orden de la lista blanca, y los filtros (tipo, estado y alcance) sólo con
/// los valores del contrato. Lo que rechaza llega como 400 con el campo.
/// </summary>
public sealed class ListHelpdeskRequestsRequestValidatorTests
{
    [Fact]
    public async Task Without_filters_and_with_every_known_value_the_query_is_valid()
    {
        var empty = await ValidateAsync(new ListHelpdeskRequestsRequest());
        var full = await ValidateAsync(new ListHelpdeskRequestsRequest
        {
            Type = "improvement",
            States = ["failed", "sending"],
            Scope = "all",
            Search = "planilla",
            Sort = "-ticketNumber",
            PageSize = PagedRequest.MaxPageSize,
        });

        Assert.True(empty.IsValid, string.Join("; ", empty.Errors));
        Assert.True(full.IsValid, string.Join("; ", full.Errors));
    }

    [Theory]
    [InlineData("sending")]
    [InlineData("received")]
    [InlineData("inProgress")]
    [InlineData("resolved")]
    [InlineData("failed")]
    [InlineData("deleted")]
    public async Task Each_of_the_six_shown_states_filters(string state)
    {
        var result = await ValidateAsync(new ListHelpdeskRequestsRequest { States = [state] });

        Assert.True(result.IsValid, string.Join("; ", result.Errors));
    }

    [Theory]
    [InlineData("ticketNumber")]
    [InlineData("-createdAtUtc")]
    [InlineData("type")]
    [InlineData("title")]
    [InlineData("requesterName")]
    [InlineData("-state")]
    public async Task Each_sortable_field_is_accepted(string sort)
    {
        Assert.True((await ValidateAsync(new ListHelpdeskRequestsRequest { Sort = sort })).IsValid);
    }

    [Fact]
    public async Task An_unknown_sort_is_rejected_on_sort()
    {
        AssertSingle(await ValidateAsync(new ListHelpdeskRequestsRequest { Sort = "description" }), "Sort", ValidationMessages.SortNotAllowed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(PagedRequest.MaxPageSize + 1)]
    public async Task A_page_size_out_of_range_is_rejected_on_page_size(int pageSize)
    {
        var error = Assert.Single((await ValidateAsync(new ListHelpdeskRequestsRequest { PageSize = pageSize })).Errors);
        Assert.Equal("PageSize", error.PropertyName);
    }

    [Theory]
    [InlineData("Scope", "everyone", "Helpdesk.Request.ScopeInvalid")]
    [InlineData("Scope", "Mine", "Helpdesk.Request.ScopeInvalid")]
    [InlineData("state", "closed", "Helpdesk.Request.StateInvalid")]
    [InlineData("state", "InProgress", "Helpdesk.Request.StateInvalid")]
    [InlineData("state", "", "Helpdesk.Request.StateInvalid")]
    [InlineData("Type", "bug", "Helpdesk.Request.TypeInvalid")]
    public async Task An_unknown_filter_is_rejected_on_its_field(string field, string value, string code)
    {
        var request = field switch
        {
            "Scope" => new ListHelpdeskRequestsRequest { Scope = value },
            "state" => new ListHelpdeskRequestsRequest { States = ["received", value] },
            _ => new ListHelpdeskRequestsRequest { Type = value },
        };

        AssertSingle(await ValidateAsync(request), field, ErrorMessages.Get(code));
    }

    [Fact]
    public async Task A_repeated_state_is_rejected_on_the_parameter_that_repeats() =>
        AssertSingle(await ValidateAsync(new ListHelpdeskRequestsRequest { States = ["received", "received"] }), "state",
            ValidationMessages.FilterValuesInvalid.Replace("{Max:N0}", "50", StringComparison.Ordinal));

    private static Task<ValidationResult> ValidateAsync(ListHelpdeskRequestsRequest request) =>
        new ListHelpdeskRequestsRequestValidator().ValidateAsync(request, TestContext.Current.CancellationToken);

    private static void AssertSingle(ValidationResult result, string field, string message)
    {
        var error = Assert.Single(result.Errors);
        Assert.Equal((field, message), (error.PropertyName, error.ErrorMessage));
    }
}
