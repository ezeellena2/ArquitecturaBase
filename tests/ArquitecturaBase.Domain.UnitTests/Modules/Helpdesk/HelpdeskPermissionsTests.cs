using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Domain.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskPermissionsTests
{
    [Fact]
    public void The_module_has_requesting_help_reading_every_request_and_deleting_company_requests()
    {
        Assert.Equal(["helpdesk.request", "helpdesk.readall", "helpdesk.delete"], HelpdeskPermissions.All);
    }

    /// <summary>La lista «De todos» está en la misma pantalla que pide «Pedir ayuda al soporte», y borrar los de la empresa incluye verlos.</summary>
    [Fact]
    public void Reading_every_request_includes_requesting_help_and_deleting_includes_reading_every_request()
    {
        Assert.Equal(
            [
                (HelpdeskPermissions.ReadAll, HelpdeskPermissions.Request),
                (HelpdeskPermissions.Delete, HelpdeskPermissions.ReadAll),
            ],
            HelpdeskPermissions.Includes.SelectMany(pair => pair.Value.Select(included => (pair.Key, included))));
    }
}
