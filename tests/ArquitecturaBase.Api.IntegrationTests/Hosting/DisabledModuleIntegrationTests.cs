using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Hangfire.Storage;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ArquitecturaBase.Api.IntegrationTests.Hosting;

[Collection(ApiTestGroup.Name)]
public sealed class DisabledModuleIntegrationTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string, string, string, string> ModuleRoutes => new()
    {
        { "WhatsApp", "/api/whatsapp/settings", "whatsapp", "whatsapp.read" },
        { "BusinessForms", "/api/forms/settings", "forms", "formtemplates.read" },
        { "ArtificialIntelligence", "/api/ai/connection", "assistant", "ai.read" },
        { "Arca", "/api/arca/connection", "arca", "arca.read" },
        { "Helpdesk", "/api/helpdesk/settings", "helpdesk", "helpdesk.readall" },
        { "ExternalDatabases", "/api/external-databases", "external-databases", "externaldatabases.read" },
        { "Mcp", "/api/mcp/connections", "mcp", "mcp.read" },
    };

    [Theory]
    [MemberData(nameof(ModuleRoutes))]
    public async Task A_disabled_module_has_no_routes_permissions_capabilities_or_jobs(
        string module, string route, string feature, string permission)
    {
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting($"Modules:{module}:Enabled", "false")
            .UseSetting($"{module}:SecretProtection:InstallationId", ""));
        using var client = host.CreateClient();

        using var missing = await client.GetAsync(route, Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal("application/problem+json", missing.Content.Headers.ContentType?.MediaType);

        using var scope = host.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync(Ct);
        Assert.DoesNotContain(route, document.Paths.Keys);
        Assert.Contains("/api/settings/presentation", document.Paths.Keys);

        using var presentation = await client.GetAsync("/api/settings/presentation", Ct);
        presentation.EnsureSuccessStatusCode();
        var features = (await presentation.ReadJsonAsync()).GetProperty("installedFeatures");
        Assert.DoesNotContain(features.EnumerateArray(), value => value.GetString() == feature);

        // The shared database was seeded with every module before starting this host.
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);
        using var profile = await client.GetWithTokenAsync("/api/me", tokens.AccessToken);
        profile.EnsureSuccessStatusCode();
        Assert.DoesNotContain((await profile.ReadJsonAsync()).GetProperty("permissions").EnumerateArray(),
            value => value.GetString() == permission);
        using var catalog = await client.GetWithTokenAsync("/api/permissions", tokens.AccessToken);
        catalog.EnsureSuccessStatusCode();
        Assert.DoesNotContain($"\"{permission}\"", await catalog.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        Assert.DoesNotContain(host.Services.GetServices<IHostedService>(), service => IsFromModule(service, module));
        var sources = scope.ServiceProvider.GetServices<IAssistantCapabilitySource>();
        Assert.DoesNotContain(sources, source => IsFromModule(source, module));
        if (module == "BusinessForms")
        {
            Assert.DoesNotContain(sources.SelectMany(source => source.Definitions),
                definition => definition.Id.StartsWith("forms.", StringComparison.Ordinal));
            var documents = scope.ServiceProvider.GetRequiredService<IStructuredDocumentChannel>();
            Assert.Equal(StructuredDocumentLoading.None, await documents.FindLoadingAsync(Guid.NewGuid(), Ct));
        }

        var registrar = host.Services.GetRequiredService<HangfireRecurringJobRegistrar>();
        Assert.DoesNotContain(registrar.Jobs, job => IsFromModule(job, module));
    }

    [Fact]
    public async Task Email_sign_in_and_the_other_modules_work_without_WhatsApp()
    {
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("Modules:WhatsApp:Enabled", "false"));
        using var client = host.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        foreach (var route in new[] { "/api/ai/assistant/bootstrap", "/api/forms/overview", "/api/arca/connection", "/api/helpdesk/settings" })
        {
            using var result = await client.GetWithTokenAsync(route, tokens.AccessToken);
            Assert.True(result.StatusCode == HttpStatusCode.OK, $"{route}: {result.StatusCode}");
        }
    }

    public static TheoryData<string, string[]> RecurringJobsByModule => new()
    {
        { "WhatsApp", ["whatsapp-message-retention"] },
        { "BusinessForms", ["form-catalog-feeds", "form-draft-retention", "form-received-document-retention"] },
        { "ArtificialIntelligence", ["ai-assistant-retention"] },
        { "Arca", ["arca-certificate-notice"] },
        { "Helpdesk", ["helpdesk-jira-sync", "helpdesk-closed-request-retention"] },
    };

    [Theory]
    [MemberData(nameof(RecurringJobsByModule))]
    public async Task Disabling_a_module_removes_its_jobs_and_reenabling_restores_them_in_the_same_database(
        string module, string[] moduleJobs)
    {
        var database = factory.NewDatabaseConnectionString("ab314_job_switch");
        await ApiFactory.CreateSchemaAsync(database, Ct);

        // Every host runs the background work of all modules: the database goes at the end, with the connections it keeps.
        try
        {
            var initial = await ReadRegisteredJobsAsync(enabled: true);
            Assert.All(moduleJobs, job => Assert.Contains(job, initial));
            Assert.Equal(initial.Except(moduleJobs, StringComparer.Ordinal), await ReadRegisteredJobsAsync(enabled: false));
            Assert.Equal(initial, await ReadRegisteredJobsAsync(enabled: true));
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }

        async Task<string[]> ReadRegisteredJobsAsync(bool enabled)
        {
            await using var host = factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ConnectionStrings:appdb", database)
                    .UseSetting("Hangfire:RunServerInBackground", "true");
                foreach (var registration in ApiTestModules.All)
                {
                    registration.EnableBackgroundProcessing(builder);
                }
                builder.UseSetting($"Modules:{module}:Enabled", enabled ? "true" : "false");
                // The registration retries a transient failure after a delay on the host clock. Nothing here advances the
                // shared fake one, so after such a failure the wait below would never end.
                builder.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton(TimeProvider.System)));
            });
            var services = host.Services;
            var startup = services.GetServices<IHostedService>().OfType<HangfireRecurringJobsStartup>().Single();
            await startup.ExecuteTask!.WaitAsync(Ct);

            using var connection = services.GetRequiredService<JobStorage>().GetConnection();
            return connection.GetRecurringJobs().Select(job => job.Id).Order(StringComparer.Ordinal).ToArray();
        }
    }

    private static bool IsFromModule(object service, string module) =>
        service.GetType().Namespace?.Contains($".Modules.{module}.", StringComparison.Ordinal) == true;
}
