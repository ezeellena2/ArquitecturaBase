using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Identity;
using ArquitecturaBase.Application.Models.Users;
using ArquitecturaBase.Domain.ValueObjects;

namespace AssistantQualification;

// The offline BusinessForms ports have no database: their access guards only ask whether the actor's account is active (F4), and every
// account is, as InMemoryUserAccounts { UnknownAccountsAreActive = true } in the app's tests. No other account is read offline.
internal sealed class QualificationActiveAccounts : IUserReader
{
    public Task<UserAccount?> FindByIdAsync(Guid userId, CancellationToken cancellationToken) =>
        Task.FromResult<UserAccount?>(new(userId, null, false, null, false, null, "es", "America/Argentina/Buenos_Aires", true, 1));
    public Task<UserSummaryRow> FindSummaryAsync(CancellationToken cancellationToken) => throw Unexpected();
    public Task<UserAccount?> FindByEmailAsync(Email email, CancellationToken cancellationToken) => throw Unexpected();
    public Task<UserAccount?> FindByExternalLoginAsync(string provider, string providerKey, CancellationToken cancellationToken) => throw Unexpected();
    public Task<UserAccount?> FindByPhoneAsync(PhoneNumber phone, CancellationToken cancellationToken) => throw Unexpected();
    public Task<bool> ExistsDeletedByEmailAsync(Email email, CancellationToken cancellationToken) => throw Unexpected();
    public Task<bool> ExistsDeletedByPhoneAsync(PhoneNumber phone, CancellationToken cancellationToken) => throw Unexpected();
    public Task<UserAccount?> FindDeletedByEmailAsync(Email email, CancellationToken cancellationToken) => throw Unexpected();
    public Task<UserAccount?> FindDeletedByPhoneAsync(PhoneNumber phone, CancellationToken cancellationToken) => throw Unexpected();
    public Task<bool> ExistsExternalLoginAsync(Guid userId, string provider, CancellationToken cancellationToken) => throw Unexpected();
    public Task<IReadOnlyCollection<string>> ListRoleNamesForUserAsync(Guid userId, CancellationToken cancellationToken) => throw Unexpected();
    public Task<UserDetailRow?> FindDetailAsync(Guid userId, CancellationToken cancellationToken) => throw Unexpected();
    public Task<int> CountActiveAdminsAsync(CancellationToken cancellationToken) => throw Unexpected();
    public Task<PagedResult<UserListRow>> ListUsersAsync(ListUsersRequest request, CancellationToken cancellationToken) => throw Unexpected();
    public Task<UserFilterCounts> CountByFilterOptionAsync(ListUsersRequest request, CancellationToken cancellationToken) => throw Unexpected();
    private static InvalidOperationException Unexpected() => new("Offline check read another account.");
}
