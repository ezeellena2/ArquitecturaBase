using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>
/// «Mis pedidos»: sin alcance lee sólo los de quien pide y sin su nombre; «De todos» exige <c>helpdesk.readall</c> y trae
/// quién pidió cada uno; una consulta inválida no llega al lector. El tipo y el estado salen como texto del contrato.
/// </summary>
public sealed class HelpdeskRequestQueryServiceTests
{
    private static readonly Guid UserId = Guid.CreateVersion7();
    private static readonly DateTime CreatedAt = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly FakePermissionService permissions = new();
    private readonly FakeReader reader = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_scope_it_reads_only_the_requests_of_the_person_without_who_asked()
    {
        var result = await ListAsync(new ListHelpdeskRequestsRequest());

        Assert.True(result.IsSuccess);
        Assert.Equal([UserId], reader.ListedFor);
        var item = Assert.Single(result.Value.Items);
        Assert.Equal(("SOP-99", "improvement", "Exportar a planilla", CreatedAt, "received", (string?)null),
            (item.TicketKey, item.Type, item.Title, item.CreatedAtUtc, item.State, item.RequesterName));
        Assert.Equal((1, 20, 1), (result.Value.Page, result.Value.PageSize, result.Value.TotalCount));
    }

    [Fact]
    public async Task Everyone_without_helpdesk_readall_is_forbidden_and_reads_nothing()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.Request];

        var result = await ListAsync(new ListHelpdeskRequestsRequest { Scope = "all" });

        Assert.Equal(HelpdeskRequestErrors.ReadAllForbidden, result.Error);
        Assert.Equal(ErrorType.Forbidden, result.Error.Type);
        Assert.Empty(reader.ListedFor);
    }

    [Fact]
    public async Task Everyone_with_helpdesk_readall_reads_every_requester_with_who_asked()
    {
        permissions.Permissions[UserId] = [HelpdeskPermissions.Request, HelpdeskPermissions.ReadAll];

        var result = await ListAsync(new ListHelpdeskRequestsRequest { Scope = "all" });

        Assert.True(result.IsSuccess);
        Assert.Equal([null], reader.ListedFor);
        Assert.Equal("Ana Pruebas", Assert.Single(result.Value.Items).RequesterName);
    }

    [Fact]
    public async Task An_invalid_query_answers_a_validation_error_before_checking_the_scope()
    {
        var result = await ListAsync(new ListHelpdeskRequestsRequest { Scope = "all", State = "closed" });

        var error = Assert.IsType<ValidationError>(result.Error);
        Assert.Equal(["state"], error.Errors.Keys);
        Assert.Empty(reader.ListedFor);
    }

    private Task<Result<PagedResult<HelpdeskRequestListItemResponse>>> ListAsync(ListHelpdeskRequestsRequest request) =>
        new HelpdeskRequestQueryService(
            RequestValidators.For(new ListHelpdeskRequestsRequestValidator()),
            new FakeCurrentUser { UserId = UserId },
            permissions,
            reader).ListAsync(request, Ct);

    private sealed class FakeReader : IHelpdeskRequestReader
    {
        /// <summary>De quién pidió la lista cada lectura: el id de la persona, o null para todos.</summary>
        public List<Guid?> ListedFor { get; } = [];

        public Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The list does not read one request.");

        public Task<PagedResult<HelpdeskRequestRow>> ListAsync(ListHelpdeskRequestsRequest request, Guid? requesterUserId, CancellationToken cancellationToken)
        {
            ListedFor.Add(requesterUserId);
            HelpdeskRequestRow row = new(Guid.CreateVersion7(), "SOP-99", HelpdeskRequestType.Improvement, "Exportar a planilla", CreatedAt,
                HelpdeskRequestState.Received, "Ana Pruebas");
            return Task.FromResult(new PagedResult<HelpdeskRequestRow>([row], request.Page, request.PageSize, 1));
        }

        public Task<IReadOnlyList<Guid>> ListDueIdsAsync(DateTime nowUtc, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The list does not dispatch.");

        public Task<bool> ExistsFailedAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("The list does not check the health.");

        public Task<IReadOnlyList<HelpdeskAttachmentFileRow>> ListAttachmentFilesAsync(Guid requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException("The list does not dispatch.");
    }
}
