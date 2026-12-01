using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskPermissionsTests
{
    [Fact]
    public void The_module_has_requesting_help_and_reading_every_request()
    {
        Assert.Equal(["helpdesk.request", "helpdesk.readall"], HelpdeskPermissions.All);
    }

    /// <summary>La lista «De todos» está en la misma pantalla que pide «Pedir ayuda al soporte».</summary>
    [Fact]
    public void Reading_every_request_includes_requesting_help()
    {
        Assert.Equal(
            [(HelpdeskPermissions.ReadAll, HelpdeskPermissions.Request)],
            HelpdeskPermissions.Includes.SelectMany(pair => pair.Value.Select(included => (pair.Key, included))));
    }
}
