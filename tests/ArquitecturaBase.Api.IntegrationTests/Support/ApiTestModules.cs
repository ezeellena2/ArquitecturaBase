using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

internal interface IApiTestModule
{
    void ConfigureSettings(IWebHostBuilder builder);
    void EnableBackgroundProcessing(IWebHostBuilder builder) { }
    void ConfigureServices(ApiFactory factory, IServiceCollection services);
    Task ConfigureSchemaAsync(ApplicationDbContext db, CancellationToken cancellationToken) => Task.CompletedTask;
    IReadOnlyCollection<string> Routes { get; }

    /// <summary>R1: las tablas del módulo que se leen enteras a propósito, su configuración (<c>QueryIndexPlanTests</c>).</summary>
    IReadOnlyCollection<string> WholeTables => [];

    /// <summary>R1: las lecturas del módulo que hoy recorren una tabla que crece, «ruta → tabla», cada una con su ticket.</summary>
    IReadOnlyCollection<string> KnownUnindexedReads => [];

    /// <summary>R8: las tablas de una sola fila del módulo que <c>RedisCache</c> sirve (<c>CachedSingletonAndConditionalGetTests</c>).</summary>
    IReadOnlyCollection<string> CachedSingletonTables => [];

    /// <summary>R4: las rutas GET del módulo que hoy llaman a un tercero cada vez que se leen, cada una con su ticket.</summary>
    IReadOnlyCollection<string> KnownExternalScreenReads => [];

    /// <summary>
    /// R4: deja la base de <paramref name="services"/> como una instalación quieta del módulo, con datos sin actividad reciente
    /// (<c>NoExternalCallsOnScreenReadTests</c>). Puede llamar a terceros: todavía no se cuenta.
    /// </summary>
    Task PrepareQuietAsync(IServiceProvider services, ApiFactory factory, CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>R4: lo que hace en reposo el trabajo de fondo del módulo que los jobs por reloj sólo encolan, como lo correría la cola.</summary>
    Task RunQuietRoundAsync(IServiceProvider services, CancellationToken cancellationToken) => Task.CompletedTask;
}

internal static class ApiTestModules
{
    public static IReadOnlyCollection<IApiTestModule> All { get; } =
        [.. typeof(ApiTestModules).Assembly.GetTypes()
            .Where(x => x.IsClass && !x.IsAbstract && typeof(IApiTestModule).IsAssignableFrom(x))
            .OrderBy(x => x.FullName, StringComparer.Ordinal)
            .Select(x => (IApiTestModule)Activator.CreateInstance(x, nonPublic: true)!)];
}
