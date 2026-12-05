using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskSimilarRequestServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ab")]
    [InlineData("  ab  ")]
    public async Task Validator_rejects_an_empty_or_too_short_title_on_title_field(string? title)
    {
        var error = await ValidateAsync(new ListSimilarHelpdeskRequestsRequest(title));

        var validation = Assert.IsType<ValidationError>(error);
        Assert.Contains("title", validation.Errors.Keys);
    }

    [Fact]
    public async Task Validator_rejects_a_title_longer_than_the_maximum_or_not_storable()
    {
        var tooLong = await ValidateAsync(new ListSimilarHelpdeskRequestsRequest(new string('a', HelpdeskRequest.MaxTitleLength + 1)));
        var invalid = await ValidateAsync(new ListSimilarHelpdeskRequestsRequest("abc\0def"));
        var valid = await ValidateAsync(new ListSimilarHelpdeskRequestsRequest("  abc  "));

        Assert.Contains("title", Assert.IsType<ValidationError>(tooLong).Errors.Keys);
        Assert.Contains("title", Assert.IsType<ValidationError>(invalid).Errors.Keys);
        Assert.Null(valid);
    }

    [Fact]
    public async Task Service_returns_empty_without_calling_reader_when_no_search_terms_remain()
    {
        var reader = new FakeReader();
        var service = CreateService(reader);

        var result = await service.ListAsync(new ListSimilarHelpdeskRequestsRequest("a b ?!&"), Ct);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value);
        Assert.Equal(0, reader.Calls);
    }

    [Fact]
    public async Task Service_passes_normalized_terms_and_maps_shown_states()
    {
        var firstId = Guid.CreateVersion7();
        var secondId = Guid.CreateVersion7();
        var reader = new FakeReader
        {
            Similar =
            [
                new HelpdeskSimilarRequestRow(firstId, "SOP-101", "Los totales no coinciden", HelpdeskRequestState.Received, HelpdeskTicketStatus.InProgress),
                new HelpdeskSimilarRequestRow(secondId, "SOP-112", "El tablero suma mal", HelpdeskRequestState.Received, null),
            ],
        };
        var service = CreateService(reader);

        var result = await service.ListAsync(new ListSimilarHelpdeskRequestsRequest("¡Los TOTALES del año!"), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(["los", "totales", "del", "ano"], reader.LastTerms);
        Assert.Equal(HelpdeskSimilarRequestService.MaxResults, reader.LastLimit);
        Assert.Equal(
            [
                new HelpdeskSimilarRequestResponse(firstId, "SOP-101", "Los totales no coinciden", "inProgress"),
                new HelpdeskSimilarRequestResponse(secondId, "SOP-112", "El tablero suma mal", "received"),
            ],
            result.Value);
    }

    private static HelpdeskSimilarRequestService CreateService(FakeReader reader) =>
        new(RequestValidators.For(new ListSimilarHelpdeskRequestsRequestValidator()), reader, NullLogger<HelpdeskSimilarRequestService>.Instance);

    private static Task<ValidationError?> ValidateAsync(ListSimilarHelpdeskRequestsRequest request) =>
        RequestValidators.For(new ListSimilarHelpdeskRequestsRequestValidator()).ValidateAsync(request, Ct);

    private sealed class FakeReader : IHelpdeskRequestReader
    {
        public int Calls { get; private set; }
        public IReadOnlyList<string> LastTerms { get; private set; } = [];
        public int LastLimit { get; private set; }
        public IReadOnlyList<HelpdeskSimilarRequestRow> Similar { get; init; } = [];

        public Task<IReadOnlyList<HelpdeskSimilarRequestRow>> ListSimilarAsync(IReadOnlyList<string> terms, int limit, CancellationToken cancellationToken)
        {
            Calls++;
            LastTerms = terms;
            LastLimit = limit;
            return Task.FromResult(Similar);
        }

        public Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ArquitecturaBase.Application.Common.Pagination.PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<Guid>> ListDueReplyIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsFailedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<HelpdeskAttachmentFileRow>> ListAttachmentFilesAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskVideoFileRow?> FindVideoFileAsync(Guid requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequestDetailRow?> FindDetailAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskCaptureFileRow?> FindCaptureAsync(Guid requestId, Guid fileId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskRequestSyncTargetRow?> FindSyncTargetAsync(Guid requestId, Guid viewerUserId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<HelpdeskProposalRequestRow?> FindByProposalIdAsync(Guid proposalId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<DateTime>> ListRecentCreationTimesAsync(Guid requesterUserId, DateTime sinceExclusiveUtc, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
