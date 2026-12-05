using ArquitecturaBase.Application.Modules.Helpdesk.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

/// <summary>Quién abre un pedido: el de una persona como hasta la fase 4, y el «Sistema» (fase 6) sólo desde «De todos».</summary>
public sealed class HelpdeskAccessPolicyTests
{
    private static readonly Guid Viewer = Guid.CreateVersion7();
    private readonly FakePermissionService permissions = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_system_request_opens_only_with_readall_even_open_or_followed()
    {
        permissions.Permissions[Viewer] = [HelpdeskPermissions.Request];
        var policy = new HelpdeskAccessPolicy(permissions);

        Assert.False(await policy.CanSeeAsync(Viewer, null, isFollowing: true, isOpen: true, Ct));

        permissions.Permissions[Viewer] = [HelpdeskPermissions.Request, HelpdeskPermissions.ReadAll];
        Assert.True(await policy.CanSeeAsync(Viewer, null, isFollowing: false, isOpen: false, Ct));
    }

    [Fact]
    public async Task A_request_of_a_person_still_opens_for_its_requester_a_follower_and_anyone_who_can_ask_while_open()
    {
        permissions.Permissions[Viewer] = [HelpdeskPermissions.Request];
        var policy = new HelpdeskAccessPolicy(permissions);
        var other = Guid.CreateVersion7();

        Assert.True(await policy.CanSeeAsync(Viewer, Viewer, isFollowing: false, isOpen: false, Ct));
        Assert.True(await policy.CanSeeAsync(Viewer, other, isFollowing: true, isOpen: false, Ct));
        Assert.True(await policy.CanSeeAsync(Viewer, other, isFollowing: false, isOpen: true, Ct));
        Assert.False(await policy.CanSeeAsync(Viewer, other, isFollowing: false, isOpen: false, Ct));
    }
}
