using System.Text.RegularExpressions;
using ArquitecturaBase.Api.Hosting;
using ArquitecturaBase.Api.IntegrationTests.Reports;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Hosting;

/// <summary>
/// The private modules that the package carries (ADR 0048), one installation at a time: each has its own, with complete reports, and
/// nothing of the others, neither services nor routes. The public application carries none, so here only the installation without
/// modules is checked; a private build runs the same class over the ones of its manifest.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class PrivateModuleIsolationTests(ApiFactory factory)
{
    public static TheoryData<string> Installations =>
        [.. Program.PrivateModules.SelectMany(module => module.Installations).Append("").Distinct(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Installations))]
    public async Task An_installation_has_its_private_modules_and_nothing_of_the_others(string installation)
    {
        string[] own = [.. Program.PrivateModules.Where(module => module.Installations.Contains(installation)).Select(module => module.Id)];
        ServiceDescriptor[] registered = [];
        await using var host = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Installation:Id", installation);
            foreach (var module in own) builder.UseSetting($"Modules:{module}:Enabled", "true");
            builder.ConfigureTestServices(services => registered = [.. services]);
        });

        var controllers = host.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .Select(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>()?.ControllerTypeInfo.ToString());
        var present = controllers.Concat(registered.SelectMany(TypesOf).Select(type => type?.ToString()))
            .OfType<string>()
            .SelectMany(name => ModuleName().Matches(name).Select(match => match.Groups["module"].Value))
            .Distinct(StringComparer.Ordinal)
            .Where(module => Program.PrivateModules.Any(known => known.Id == module));

        // A module can be only a landing, without code of the back.
        var withCode = own.Where(module => HasCode(module));

        Assert.NotEmpty(registered);
        Assert.Equal(withCode.Order(StringComparer.Ordinal), present.Order(StringComparer.Ordinal));
        await using var scope = host.Services.CreateAsyncScope();
        Assert.Empty(ReportCompositionTests.Mistakes([.. scope.ServiceProvider.GetServices<IReportSource>()],
            scope.ServiceProvider.GetRequiredService<IPermissionCatalog>().Contains));

        var landings = Program.PrivateModules.Where(module => own.Contains(module.Id) && module.HasLanding)
            .Select(module => PrivateLandingCapabilitySource.Prefix + module.Id);
        Assert.Equal(landings, scope.ServiceProvider.GetServices<IClientCapabilitySource>().SelectMany(source => source.InstalledFeatures)
            .Where(feature => feature.StartsWith(PrivateLandingCapabilitySource.Prefix, StringComparison.Ordinal)));
    }

    private static bool HasCode(string module) => AppDomain.CurrentDomain.GetAssemblies()
        .Where(assembly => assembly.GetName().Name is "ArquitecturaBase.Application" or "ArquitecturaBase.Infrastructure" or "ArquitecturaBase.Api")
        .SelectMany(assembly => assembly.GetTypes())
        .Any(type => type.Namespace?.Split('.') is [_, _, "Modules", var name, ..] && name == module);

    private static IEnumerable<Type?> TypesOf(ServiceDescriptor service) => service.IsKeyedService
        ? [service.ServiceType, service.KeyedImplementationType, service.KeyedImplementationInstance?.GetType()]
        :
        [
            service.ServiceType, service.ImplementationType, service.ImplementationInstance?.GetType(),
            service.ImplementationFactory?.Method.DeclaringType, (service.ImplementationInstance as DispatchRoute)?.MessageType,
        ];

    [GeneratedRegex(@"ArquitecturaBase\.\w+\.Modules\.(?<module>\w+)")]
    private static partial Regex ModuleName();
}
