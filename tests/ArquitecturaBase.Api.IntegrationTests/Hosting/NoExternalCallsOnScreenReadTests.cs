using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Jobs;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace ArquitecturaBase.Api.IntegrationTests.Hosting;

/// <summary>
/// R4, terceros a pedido (paso 16 de la revisión integral del 12/12): leer otra vez una pantalla no llama a ningún tercero, y
/// una instalación quieta tampoco cuando cada job por reloj llega a su hora. Una lectura de terceros pasa por el caché la
/// segunda vez, o espera el botón que la pide. <see cref="ExternalCallCounter"/> cuenta lo que sale por cada cliente con nombre.
/// La regresión que la revisión describe es el sync de Jira, que en reposo preguntaba cada dos minutos (M1): cada módulo deja su
/// base como una instalación quieta y corre lo que sus jobs encolan (<see cref="IApiTestModule.PrepareQuietAsync"/>).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class NoExternalCallsOnScreenReadTests(ApiFactory factory)
{
    private const string ControlClient = "r4-control";

    // El stream de avisos no termina. Lo que hoy llama a un tercero en cada lectura lo declara su módulo, con su ticket
    // (IApiTestModule.KnownExternalScreenReads), y sale de la lista al arreglarse.
    private static readonly HashSet<string> SkippedRoutes = new(StringComparer.Ordinal) { "/api/live-notices" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_request_through_a_named_client_is_counted_with_its_client()
    {
        var counter = new ExternalCallCounter();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IHttpMessageHandlerBuilderFilter>(counter);
            services.AddHttpClient(ControlClient).ConfigurePrimaryHttpMessageHandler(() => new AnsweringHandler());
        }));
        var clients = host.Services.GetRequiredService<IHttpClientFactory>();
        Assert.Empty(counter.Calls);

        using var response = await clients.CreateClient(ControlClient).GetAsync(new Uri("https://tercero.example.test/estado"), Ct);

        Assert.Equal([$"{ControlClient} GET tercero.example.test/estado"], counter.Calls);
    }

    [Fact]
    public async Task Reading_a_screen_again_and_every_job_of_a_quiet_installation_call_no_third_party()
    {
        var counter = new ExternalCallCounter();
        var database = factory.NewDatabaseConnectionString("no_external_calls");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        try
        {
            await using var host = factory.WithWebHostBuilder(builder => builder
                .UseSetting("ConnectionStrings:appdb", database)
                .ConfigureTestServices(services => services.AddSingleton<IHttpMessageHandlerBuilderFilter>(counter)));
            await host.Services.SeedDatabaseAsync(Ct);
            using var client = host.CreateClient();
            var admin = await AdminUsersApi.SignInAsync(factory, client);

            var screens = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var route in Routes(host.Services))
            {
                using (await admin.SendAsync(HttpMethod.Get, route))
                {
                }

                counter.Clear();
                using (await admin.SendAsync(HttpMethod.Get, route))
                {
                }

                if (counter.Calls.Count > 0)
                {
                    screens[route] = string.Join(", ", counter.Calls);
                }
            }

            var known = ApiTestModules.All.SelectMany(module => module.KnownExternalScreenReads).ToHashSet(StringComparer.Ordinal);
            var unexpected = screens.Where(screen => !known.Contains(screen.Key)).Select(screen => $"{screen.Key}: {screen.Value}").ToArray();
            Assert.True(unexpected.Length == 0,
                $"Screens that call a third party every time they are read:{Environment.NewLine}{string.Join(Environment.NewLine, unexpected)}");
            var fixedScreens = known.Where(route => !screens.ContainsKey(route)).Order(StringComparer.Ordinal).ToArray();
            Assert.True(fixedScreens.Length == 0,
                $"They no longer call; take them out of KnownExternalScreenReads:{Environment.NewLine}{string.Join(Environment.NewLine, fixedScreens)}");

            foreach (var module in ApiTestModules.All)
            {
                await module.PrepareQuietAsync(host.Services, factory, Ct);
            }

            counter.Clear();
            foreach (var job in host.Services.GetServices<IHangfireRecurringJob>())
            {
                await job.RunAsync(Ct);
            }

            foreach (var module in ApiTestModules.All)
            {
                await module.RunQuietRoundAsync(host.Services, Ct);
            }

            Assert.True(counter.Calls.Count == 0,
                $"A quiet installation called a third party:{Environment.NewLine}{string.Join(Environment.NewLine, counter.Calls)}");
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(database);
        }
    }

    private static string[] Routes(IServiceProvider services) =>
    [
        .. services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods
                .Contains("GET", StringComparer.OrdinalIgnoreCase) == true)
            .Select(endpoint => "/" + endpoint.RoutePattern.RawText?.Trim('/'))
            .Where(path => path.StartsWith("/api/", StringComparison.Ordinal) && !path.Contains('{', StringComparison.Ordinal)
                && !SkippedRoutes.Contains(path))
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal),
    ];

    private sealed class AnsweringHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { RequestMessage = request });
    }
}
