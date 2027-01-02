using ArquitecturaBase.Api.Hosting;
using Microsoft.Extensions.Configuration;

namespace ArquitecturaBase.Api.IntegrationTests.Hosting;

/// <summary>
/// Which modules an installation runs (ADR 0040 and 0048), without a host. The package of these tests carries two private
/// modules, each one of its own installation. The build of both, with its routes, permissions and jobs, is checked by the
/// harness of the private build.
/// </summary>
public sealed class ModuleSwitchesTests
{
    private const string North = "north";
    private const string South = "south";

    private static readonly PrivateModule[] Package =
    [
        new("Windmill", [North], (_, _) => { }),
        new("Orchard", [South, "east"], (_, _) => { }),
    ];

    [Fact]
    public void A_module_of_the_template_runs_unless_the_installation_turns_it_off()
    {
        var switches = Switches(("Modules:Rainfall:Enabled", "false"));

        Assert.True(switches.IsModuleEnabled("Tides"));
        Assert.False(switches.IsModuleEnabled("Rainfall"));
    }

    [Fact]
    public void A_private_module_stays_off_until_its_installation_turns_it_on()
    {
        Assert.False(Switches(("Installation:Id", North)).IsModuleEnabled("Windmill"));
        Assert.False(Switches(("Installation:Id", North), ("Modules:Windmill:Color", "red")).IsModuleEnabled("Windmill"));
        Assert.False(Switches(("Installation:Id", North), ("Modules:Windmill:Enabled", "false")).IsModuleEnabled("Windmill"));
    }

    [Fact]
    public void An_installation_runs_its_own_private_module_and_not_the_one_of_another()
    {
        var switches = Switches(("Installation:Id", North), ("Modules:Windmill:Enabled", "true"));

        Assert.True(switches.IsModuleEnabled("Windmill"));
        Assert.True(switches.IsModuleEnabled("windmill"));
        Assert.False(switches.IsModuleEnabled("Orchard"));
        Assert.True(switches.BelongsToDisabledModule("ArquitecturaBase.Api.Modules.Orchard.Controllers"));
        Assert.False(switches.BelongsToDisabledModule("ArquitecturaBase.Api.Modules.Windmill.Controllers"));
        switches.EnsureEveryEnabledModuleIsPackaged();
    }

    [Fact]
    public void Only_a_private_module_turned_on_has_its_web_files()
    {
        var switches = Switches(("Installation:Id", North), ("Modules:Windmill:Enabled", "true"), ("Modules:Tides:Enabled", "true"));

        Assert.True(switches.IsPrivateModuleEnabled("Windmill"));
        Assert.False(switches.IsPrivateModuleEnabled("Orchard"));
        Assert.False(switches.IsPrivateModuleEnabled("Tides"));
        Assert.False(switches.IsPrivateModuleEnabled("Volcano"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(South)]
    [InlineData("North")]
    public void Turning_on_the_private_module_of_another_installation_stops_the_start(string? installation)
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Switches(("Installation:Id", installation), ("Modules:Windmill:Enabled", "true")));

        Assert.Equal("The module Windmill is not assigned to this installation (Installation:Id).", error.Message);
    }

    [Fact]
    public void Turning_on_a_module_that_the_package_does_not_carry_stops_the_start()
    {
        var switches = Switches(("Installation:Id", North), ("Modules:Tides:Enabled", "true"), ("Modules:Volcano:Enabled", "true"));
        Assert.True(switches.IsModuleEnabled("Tides"));

        var error = Assert.Throws<InvalidOperationException>(switches.EnsureEveryEnabledModuleIsPackaged);

        Assert.Equal("This package does not carry the module Volcano, which the configuration turns on.", error.Message);
    }

    [Fact]
    public void A_module_that_the_package_does_not_carry_changes_nothing_while_it_is_off()
    {
        var switches = Switches(("Modules:Volcano:Enabled", "false"));

        switches.EnsureEveryEnabledModuleIsPackaged();
    }

    private static ModuleSwitches Switches(params (string Key, string? Value)[] settings) =>
        new(new ConfigurationBuilder()
            .AddInMemoryCollection(settings.Select(setting => KeyValuePair.Create(setting.Key, setting.Value)))
            .Build(), Package);
}
