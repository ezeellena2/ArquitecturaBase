using ArquitecturaBase.Application.Channels.Reports;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Tests.Shared.Reports;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Application.UnitTests.Channels.Reports;

public sealed class ReportClientCapabilitySourceTests
{
    [Fact]
    public void An_installation_says_that_it_has_reports_only_with_one_of_them()
    {
        Assert.Empty(Features(new ServiceCollection()));
        Assert.Equal(["reports"], Features(new ServiceCollection().AddScoped<IReportSource>(_ => new SalesReport())));
    }

    private static IReadOnlyCollection<string> Features(IServiceCollection services)
    {
        using var provider = services.BuildServiceProvider();
        return new ReportClientCapabilitySource(provider.GetRequiredService<IServiceProviderIsService>()).InstalledFeatures;
    }
}
