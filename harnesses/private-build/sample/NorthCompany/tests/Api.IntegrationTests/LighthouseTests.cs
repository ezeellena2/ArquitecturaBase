using System.Net;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Lighthouse;

/// <summary>
/// What a private module checks of itself: in its installation it works as one of the template, with its permissions, texts, report,
/// job and queue, and in any other installation of the same package it does not exist, not even for an administrator.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class LighthouseTests(ApiFactory factory)
{
    private const string Route = "/api/lighthouse/signals/L-1";
    private const string Report = "/api/reports/lighthouse-signals";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task In_its_installation_it_asks_for_a_session_and_for_its_permission()
    {
        await using var host = await StartAsync("north", enabled: true);
        using var client = host.CreateClient();
        using var anonymous = await client.GetAsync(Route, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var admin = await AdminUsersApi.SignInAsync(factory, client);
        var email = TestEmails.Unique("keeper");
        await admin.CreateOkAsync(new { email, roles = Array.Empty<string>() });
        using var other = host.CreateClient();
        var withoutPermission = await other.LoginAsync(factory, email);
        foreach (var address in new[] { Route, Report })
        {
            using var forbidden = await other.GetWithTokenAsync(address, withoutPermission.AccessToken);
            Assert.True(forbidden.StatusCode == HttpStatusCode.Forbidden, $"{address}: {forbidden.StatusCode}");
        }
    }

    [Fact]
    public async Task In_its_installation_it_answers_with_its_texts_in_both_languages()
    {
        await using var host = await StartAsync("north", enabled: true);
        using var client = host.CreateClient();
        var token = (await client.LoginAsync(factory, ApiFactory.AdminEmail)).AccessToken;

        Assert.Equal("Este", (await ReadAsync(client, token, Route, "es")).GetProperty("coast").GetString());
        Assert.Equal("Señales de los faros", (await ReadAsync(client, token, Report, "es")).GetProperty("title").GetString());
        Assert.Equal("Lighthouse signals", (await ReadAsync(client, token, Report, "en")).GetProperty("title").GetString());
        foreach (var (culture, message, area, menu) in new[]
        {
            ("es", "No encontramos esa señal.", "Faros", "Navegación"), ("en", "We couldn't find that signal.", "Lighthouses", "Navigation"),
        })
        {
            var listed = Assert.Single((await ReadAsync(client, token, "/api/reports", culture)).EnumerateArray());
            Assert.Equal(("lighthouse-signals", menu), (listed.GetProperty("key").GetString(), listed.GetProperty("area").GetProperty("name").GetString()));
            var missing = await ReadAsync(client, token, "/api/lighthouse/signals/L-9", culture, HttpStatusCode.NotFound);
            Assert.Equal("Lighthouse.Signal.NotFound", missing.GetProperty("code").GetString());
            Assert.Equal(message, missing.GetProperty("detail").GetString());
            Assert.Contains((await ReadAsync(client, token, "/api/permissions", culture)).EnumerateArray(),
                group => group.GetProperty("name").GetString() == area);
        }

        Assert.Contains("/api/lighthouse/signals/{code}", await DocumentedPathsAsync(host));
        Assert.Contains(host.Services.GetRequiredService<HangfireRecurringJobRegistrar>().Jobs, job => job.JobId == "lighthouse-review");
        Assert.Contains(host.Services.GetServices<DispatchRoute>(), route => route.Name == "lighthouse-signals");
    }

    [Theory]
    [InlineData("north")]
    [InlineData("south")]
    public async Task Where_it_is_off_it_does_not_exist_even_for_an_administrator(string installation)
    {
        await using var host = await StartAsync(installation, enabled: false);
        using var client = host.CreateClient();
        var token = (await client.LoginAsync(factory, ApiFactory.AdminEmail)).AccessToken;

        foreach (var address in new[] { Route, Report })
        {
            using var missing = await client.GetWithTokenAsync(address, token);
            Assert.True(missing.StatusCode == HttpStatusCode.NotFound, $"{address}: {missing.StatusCode}");
        }

        Assert.Equal(0, (await ReadAsync(client, token, "/api/reports", "es")).GetArrayLength());
        Assert.DoesNotContain("/api/lighthouse/signals/{code}", await DocumentedPathsAsync(host));
        Assert.DoesNotContain("lighthouse", (await ReadAsync(client, token, "/api/permissions", "es")).GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(host.Services.GetRequiredService<HangfireRecurringJobRegistrar>().Jobs, job => job.JobId == "lighthouse-review");
        Assert.DoesNotContain(host.Services.GetServices<DispatchRoute>(), route => route.Name == "lighthouse-signals");
    }

    [Theory]
    [InlineData("south")]
    [InlineData("")]
    public void It_cannot_be_turned_on_in_another_installation(string installation)
    {
        using var host = Host(installation, enabled: true);

        var error = Assert.ThrowsAny<Exception>(() => host.Services);

        Assert.Contains("The module Lighthouse is not assigned to this installation", error.ToString(), StringComparison.Ordinal);
    }

    private WebApplicationFactory<Program> Host(string installation, bool enabled, string? database = null) => factory.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("Installation:Id", installation).UseSetting("Modules:Lighthouse:Enabled", enabled ? "true" : "false");
        if (database is not null) builder.UseSetting("ConnectionStrings:appdb", database);
    });

    // A database of its own: the seed gives the administrator the permissions of what this installation has.
    private async Task<WebApplicationFactory<Program>> StartAsync(string installation, bool enabled)
    {
        var database = factory.NewDatabaseConnectionString("lighthouse");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        var host = Host(installation, enabled, database);
        await host.Services.SeedDatabaseAsync(Ct);
        return host;
    }

    private static async Task<JsonElement> ReadAsync(HttpClient client, string token, string address, string culture,
        HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await client.GetWithTokenAsync(address, token, culture);
        Assert.True(response.StatusCode == expected, $"{address}: {response.StatusCode}");
        return await response.ReadJsonAsync();
    }

    private static async Task<IEnumerable<string>> DocumentedPathsAsync(WebApplicationFactory<Program> host)
    {
        using var scope = host.Services.CreateScope();
        var document = await scope.ServiceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1").GetOpenApiDocumentAsync(Ct);
        return document.Paths.Keys;
    }
}
