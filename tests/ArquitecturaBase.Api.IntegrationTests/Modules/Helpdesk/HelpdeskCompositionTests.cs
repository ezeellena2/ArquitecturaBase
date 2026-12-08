using System.Globalization;
using System.Net;
using System.Reflection;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.Modules.Helpdesk;
using ArquitecturaBase.Api.Modules.Helpdesk.Routing;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;
using Microsoft.AspNetCore.Mvc.ApplicationModels;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// El módulo instalado y compuesto, sin pedidos todavía: <c>Helpdesk:Jira:BaseUrl</c> lo prende. Apagado, la Api arranca
/// igual, el front no ve la sección y no hay worker del envío ni chequeo en <c>/health</c>; a medias, la Api no arranca.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskCompositionTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task On_the_presentation_advertises_the_support_section()
    {
        Assert.Contains("helpdesk", await InstalledFeaturesAsync(factory));
    }

    [Fact]
    public async Task Without_a_jira_connection_the_api_starts_without_the_support_section()
    {
        await using var api = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));

        Assert.DoesNotContain("helpdesk", await InstalledFeaturesAsync(api));
    }

    [Fact]
    public void On_the_dispatch_and_retention_workers_and_the_health_check_exist_and_off_none_does()
    {
        using var off = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));

        Assert.Equal((true, true, true, true, true), Dispatch(factory));
        Assert.Equal((false, false, false, false, false), Dispatch(off));
    }

    [Theory]
    [InlineData("Helpdesk:Jira:ApiToken", "")]
    [InlineData("Helpdesk:Jira:ProjectKey", "")]
    [InlineData("Helpdesk:CustomerLabel", "Cliente Pruebas")]
    [InlineData("Helpdesk:Jira:BaseUrl", "http://soporte.example.atlassian.net")]
    public async Task A_half_configured_connection_stops_the_api_from_starting(string key, string value)
    {
        await using var api = factory.WithWebHostBuilder(builder => builder.UseSetting(key, value));

        var exception = Record.Exception(() => api.Services);

        var failure = Assert.IsType<OptionsValidationException>(Unwrap(exception));
        Assert.Contains(key, failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(HelpdeskTestModule.ApiToken, failure.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_permission_catalog_includes_the_module_permissions_with_their_texts()
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo("es");
        try
        {
            var catalog = factory.Services.GetRequiredService<IPermissionCatalog>();
            Assert.All(HelpdeskPermissions.All, code => Assert.True(catalog.Contains(code), code));
            Assert.Equal("Soporte", catalog.Area("helpdesk"));
            Assert.Equal("Pedir ayuda al soporte", catalog.Name(HelpdeskPermissions.Request));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void Off_the_route_convention_removes_only_the_module_controllers(bool enabled, int remaining)
    {
        // Cualquier tipo sirve de controller para la convención: lo que mira es su namespace.
        var application = new ApplicationModel();
        application.Controllers.Add(new ControllerModel(typeof(HelpdeskApiRegistration).GetTypeInfo(), []));
        application.Controllers.Add(new ControllerModel(typeof(Program).GetTypeInfo(), []));

        new ConditionalHelpdeskRouteConvention(enabled).Apply(application);

        Assert.Equal(remaining, application.Controllers.Count);
        Assert.Contains(application.Controllers, controller => controller.ControllerType == typeof(Program).GetTypeInfo());
    }

    // Whether the host registers the dispatch processor, retention and failure workers, takes the failures from the logs (fase 6) and
    // has the helpdesk readiness check.
    private static (bool Worker, bool Retention, bool Failures, bool FailureLogs, bool HealthCheck) Dispatch(WebApplicationFactory<Program> api) =>
        (api.Services.GetService<HelpdeskDispatchProcessor>() is not null,
            api.Services.GetServices<IHangfireRecurringJob>().OfType<HelpdeskClosedRequestRetentionJob>().Any(),
            api.Services.GetServices<IHostedService>().OfType<HelpdeskFailureBackgroundService>().Any(),
            api.Services.GetServices<ILoggerProvider>().OfType<HelpdeskFailureLoggerProvider>().Any(),
            api.Services.GetRequiredService<IOptions<HealthCheckServiceOptions>>().Value.Registrations.Any(check => check.Name == HelpdeskHealthCheck.Name));

    private static async Task<string?[]> InstalledFeaturesAsync(WebApplicationFactory<Program> api)
    {
        using var client = api.CreateClient();
        using var response = await client.GetAsync("/api/settings/presentation", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var presentation = await response.ReadJsonAsync();
        return [.. presentation.GetProperty("installedFeatures").EnumerateArray().Select(value => value.GetString())];
    }

    private static Exception? Unwrap(Exception? exception)
    {
        while (exception is AggregateException or TargetInvocationException && exception.InnerException is not null)
        {
            exception = exception.InnerException;
        }

        return exception;
    }
}
