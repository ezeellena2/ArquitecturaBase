using System.Net;
using System.Net.Http.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Integrations.Caching;
using ArquitecturaBase.Application.Services.Settings;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Testcontainers.Redis;

namespace ArquitecturaBase.Api.IntegrationTests;

[Collection(ApiTestGroup.Name)]
public sealed class LocalizationTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Problem_is_in_spanish_without_accept_language()
    {
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(HttpMethod.Post, "/test/widgets", JsonContent.Create(new { name = "" }));
        var problem = await response.ReadJsonAsync();

        Assert.Equal("Datos inválidos", problem.GetProperty("title").GetString());
        Assert.Equal("Revisá los campos marcados.", problem.GetProperty("detail").GetString());
        Assert.Equal("Este campo es obligatorio.", problem.GetProperty("errors").GetProperty("name")[0].GetString());
    }

    [Theory]
    [InlineData("en", "Invalid data", "Check the highlighted fields.", "This field is required.")]
    [InlineData("en-US", "Invalid data", "Check the highlighted fields.", "This field is required.")]
    [InlineData("es-AR", "Datos inválidos", "Revisá los campos marcados.", "Este campo es obligatorio.")]
    public async Task Problem_follows_accept_language(string language, string title, string detail, string fieldMessage)
    {
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(
            HttpMethod.Post, "/test/widgets", JsonContent.Create(new { name = "" }), language);
        var problem = await response.ReadJsonAsync();

        Assert.Equal(title, problem.GetProperty("title").GetString());
        Assert.Equal(detail, problem.GetProperty("detail").GetString());
        Assert.Equal(fieldMessage, problem.GetProperty("errors").GetProperty("name")[0].GetString());
    }

    [Fact]
    public async Task Not_found_has_translated_title_code_and_content_language()
    {
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(HttpMethod.Get, $"/test/widgets/{Guid.CreateVersion7()}", language: "en");
        var problem = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("Not found", problem.GetProperty("title").GetString());
        Assert.Equal("Widget not found.", problem.GetProperty("detail").GetString());
        Assert.Equal("Test.Widget.NotFound", problem.GetProperty("code").GetString());
        Assert.Equal("en", Assert.Single(response.Content.Headers.ContentLanguage));
    }

    [Fact]
    public async Task Admitted_requests_use_the_stored_default_language_without_running_the_presentation_service()
    {
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(Ct);
        var previousCulture = await factory.ExecuteDbContextAsync(db => db.SystemSettings
            .Select(settings => settings.DefaultCulture).SingleAsync(Ct));
        try
        {
            await SetDefaultCultureAsync("en", Ct);
            var logCategory = typeof(SystemSettingsService).FullName;
            await using var api = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:cache", redis.GetConnectionString())
                .UseSetting("Logging:LogLevel:" + logCategory, "Information")
                .ConfigureTestServices(services => services.AddLogging(logging => logging.AddFakeLogging())));
            using var client = api.CreateClient();

            // El endpoint de presentación sí usa el servicio y deja sus dos logs.
            using var presentation = await client.SendAsync(HttpMethod.Get, "/api/settings/presentation", language: "en");
            Assert.Equal(HttpStatusCode.OK, presentation.StatusCode);

            await AssertUnauthorizedInEnglishAsync(client);
            await redis.StopAsync(Ct);
            await AssertUnauthorizedInEnglishAsync(client);

            Assert.Equal(["Handling GetSystemPresentation", "Handled GetSystemPresentation"],
                api.Services.GetFakeLogCollector().GetSnapshot()
                    .Where(log => log.Category == logCategory).Select(log => log.Message));
        }
        finally
        {
            await SetDefaultCultureAsync(previousCulture, CancellationToken.None);
        }
    }

    private static async Task AssertUnauthorizedInEnglishAsync(HttpClient client)
    {
        using var response = await client.GetAsync(new Uri("/api/me", UriKind.Relative), Ct);
        var problem = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("en", Assert.Single(response.Content.Headers.ContentLanguage));
        Assert.Equal("You need to sign in to continue.", problem.GetProperty("detail").GetString());
    }

    private Task SetDefaultCultureAsync(string culture, CancellationToken cancellationToken) =>
        factory.ExecuteScopeAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            var settings = await db.SystemSettings.SingleAsync(cancellationToken);
            Assert.True(settings.Update(culture, null, null, null).IsSuccess);
            await db.SaveChangesAsync(cancellationToken);
            await services.GetRequiredService<ISystemSettingsCache>().InvalidateAsync(cancellationToken);
        });
}
