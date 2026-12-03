using System.Globalization;
using ArquitecturaBase.Application.Modules.Helpdesk.Channels;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.UnitTests.Modules.Helpdesk;

public sealed class HelpdeskPermissionCatalogSourceTests
{
    [Fact]
    public void The_module_contributes_requesting_help_reading_every_request_and_deleting()
    {
        var source = new HelpdeskPermissionCatalogSource();

        Assert.Equal(["helpdesk.request", "helpdesk.readall", "helpdesk.delete"], source.Codes);
        Assert.Equal(["helpdesk.request"], source.Includes["helpdesk.readall"]);
        Assert.Equal(["helpdesk.readall"], source.Includes["helpdesk.delete"]);
    }

    [Theory]
    [InlineData("es", "Soporte", "Pedir ayuda al soporte", "Ver los pedidos de la empresa", "Borrar pedidos de la empresa")]
    [InlineData("en", "Support", "Ask support for help", "View the company's requests", "Delete the company's requests")]
    public void Texts_follow_the_culture_of_the_request(string culture, string area, string request, string readAll, string delete)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try
        {
            var source = new HelpdeskPermissionCatalogSource();
            Assert.Equal(area, source.Area("helpdesk"));
            Assert.Equal(request, source.Name(HelpdeskPermissions.Request));
            Assert.Equal(readAll, source.Name(HelpdeskPermissions.ReadAll));
            Assert.Equal(delete, source.Name(HelpdeskPermissions.Delete));
            Assert.All(HelpdeskPermissions.All, code => Assert.False(string.IsNullOrWhiteSpace(source.Description(code))));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
