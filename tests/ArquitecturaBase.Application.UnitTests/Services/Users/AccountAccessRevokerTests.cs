using ArquitecturaBase.Application.Services.Users;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;

namespace ArquitecturaBase.Application.UnitTests.Services.Users;

public sealed class AccountAccessRevokerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Locks_the_account_and_revokes_its_sessions()
    {
        var locks = new InMemoryLoginLinkRepository();
        var signIn = new FakeSignInService();
        var revoker = new AccountAccessRevoker(locks, signIn);
        var userId = Guid.CreateVersion7();

        await revoker.LockAsync(userId, Ct);
        await revoker.RevokeAsync(userId, Ct);

        Assert.Equal([userId], locks.LockedAccounts);
        Assert.Equal([userId], signIn.RevokedUsers);
    }
}
