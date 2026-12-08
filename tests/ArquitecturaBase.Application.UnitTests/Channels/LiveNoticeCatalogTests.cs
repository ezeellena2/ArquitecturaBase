using ArquitecturaBase.Application.Channels;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Models.Notifications;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Channels;

public sealed class LiveNoticeCatalogTests
{
    [Fact]
    public void Without_module_sources_only_the_system_permissions_notice_is_registered()
    {
        var catalog = new LiveNoticeCatalog(new PermissionCatalog([]), []);

        Assert.Equal([SystemLiveNotices.Permissions], catalog.Types);
        Assert.True(catalog.Contains(SystemLiveNotices.Permissions));
        Assert.Empty(catalog.RequiredPermissions(SystemLiveNotices.Permissions));
        Assert.False(catalog.Contains("control.updated"));
    }

    [Fact]
    public void Module_sources_compose_their_notice_types_and_required_permissions()
    {
        var permissions = new PermissionCatalog([new ControlPermissionSource(["control.read", "control.manage"])]);
        var catalog = new LiveNoticeCatalog(
            permissions,
            [new ControlNoticeSource(new()
            {
                ["control.thread"] = ["control.read"],
                ["control.personal"] = [],
            })]);

        Assert.True(catalog.Contains("control.thread"));
        Assert.Equal(["control.read"], catalog.RequiredPermissions("control.thread"));
        Assert.True(catalog.Contains("control.personal"));
        Assert.Empty(catalog.RequiredPermissions("control.personal"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("noprefix")]
    [InlineData("Upper.Case")]
    [InlineData("control..item")]
    [InlineData(".control.item")]
    [InlineData("control.item.")]
    [InlineData("system.custom")]
    public void Invalid_or_reserved_notice_type_names_fail_composition(string invalidType)
    {
        var permissions = new PermissionCatalog([]);

        Assert.Throws<InvalidOperationException>(() => new LiveNoticeCatalog(
            permissions,
            [new ControlNoticeSource(new() { [invalidType] = [] })]));
    }

    [Fact]
    public void Duplicate_notice_types_across_sources_fail_composition()
    {
        var permissions = new PermissionCatalog([new ControlPermissionSource(["control.read"])]);
        var source = new ControlNoticeSource(new() { ["control.thread"] = ["control.read"] });

        Assert.Throws<InvalidOperationException>(() => new LiveNoticeCatalog(permissions, [source, source]));
    }

    [Fact]
    public void Declaring_a_permission_absent_from_the_permission_catalog_fails_composition()
    {
        var permissions = new PermissionCatalog([]);

        Assert.Throws<InvalidOperationException>(() => new LiveNoticeCatalog(
            permissions,
            [new ControlNoticeSource(new() { ["control.thread"] = ["control.read"] })]));
    }

    [Fact]
    public void Core_and_all_present_modules_compose_valid_live_notice_sources()
    {
        var services = new ServiceCollection();
        services.AddApplication();
        TestSupport.ModuleApplicationRegistration.AddAll(services);
        using var provider = services.BuildServiceProvider();

        var catalog = provider.GetRequiredService<ILiveNoticeCatalog>();

        Assert.True(catalog.Contains(SystemLiveNotices.Permissions));
    }

    private sealed class ControlNoticeSource(Dictionary<string, IReadOnlyCollection<string>> notices) : ILiveNoticeTypeSource
    {
        public IReadOnlyDictionary<string, IReadOnlyCollection<string>> NoticePermissions => notices;
    }

    private sealed class ControlPermissionSource(IReadOnlyCollection<string> codes) : IPermissionCatalogSource
    {
        public IReadOnlyCollection<string> Codes => codes;
        public IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes => new Dictionary<string, IReadOnlyCollection<string>>();
        public string Area(string area) => "Control";
        public string Name(string code) => code;
        public string Description(string code) => code;
    }
}
