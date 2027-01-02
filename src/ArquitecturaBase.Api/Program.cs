using ArquitecturaBase.Api.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms;
using ArquitecturaBase.Api;
using ArquitecturaBase.Api.Authentication;
using ArquitecturaBase.Api.Hosting;
using ArquitecturaBase.Api.Modules.WhatsApp;            // módulo WhatsApp
using ArquitecturaBase.Api.Modules.ArtificialIntelligence;
using ArquitecturaBase.Api.Modules.ExternalDatabases;
using ArquitecturaBase.Api.Modules.Mcp;
using ArquitecturaBase.Api.Modules.Arca;                 // módulo ARCA
using ArquitecturaBase.Api.Modules.Helpdesk;             // módulo Soporte
using ArquitecturaBase.Api.OpenApi;
using ArquitecturaBase.Api.RateLimiting;
using ArquitecturaBase.Api.RequestContext;
using ArquitecturaBase.Application;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.WhatsApp;    // módulo WhatsApp
using ArquitecturaBase.Application.Modules.ArtificialIntelligence;
using ArquitecturaBase.Application.Modules.ExternalDatabases;
using ArquitecturaBase.Application.Modules.Mcp;
using ArquitecturaBase.Application.Modules.Arca;         // módulo ARCA
using ArquitecturaBase.Application.Modules.Helpdesk;     // módulo Soporte
using ArquitecturaBase.Infrastructure;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp; // módulo WhatsApp
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases;
using ArquitecturaBase.Infrastructure.Modules.Mcp;
using ArquitecturaBase.Infrastructure.Modules.Arca;      // módulo ARCA
using ArquitecturaBase.Infrastructure.Modules.Helpdesk;  // módulo Soporte
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();
builder.AddRedisCaching();

builder.Services.AddTrustedForwardedHeaders(builder.Configuration, builder.Environment);

// Hasta 25 s para terminar los pedidos en curso y frenar los workers, contra los 60 que la Container App da antes de matar
// la réplica (terminationGracePeriodSeconds, docs/deploy/azure-setup.md). Con los 30 por defecto de los dos no había margen.
builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(25));
builder.Services.Configure<HostOptions>(options => options.ServicesStopConcurrently = true); // N8: cada worker frena enseguida, no en fila.

var moduleSwitches = new ModuleSwitches(builder.Configuration, PrivateModules);
builder.Services
    .AddApplication()
    .AddInfrastructure(builder.Configuration, builder.Environment)
    .AddPresentation();

builder.Services.Configure<MvcOptions>(options => options.Conventions.Add(new DisabledModuleRouteConvention(moduleSwitches)));

// Módulo WhatsApp (ADR 0007). Para quitarlo: este bloque, los tres using marcados y docs/guides/quitar-whatsapp.md.
// Apagado sin WhatsApp:PhoneNumberId, como Google sin su ClientId: la app arranca igual.
if (moduleSwitches.IsModuleEnabled("WhatsApp"))
{
    builder.Services
        .AddWhatsAppApplication()
        .AddWhatsAppInfrastructure(builder.Configuration)
        .AddWhatsAppApi();
}

// Optional AI connection module. Its external encryption key ring is required; a provider API key is not.
if (moduleSwitches.IsModuleEnabled("ArtificialIntelligence"))
{
    builder.Services
        .AddArtificialIntelligenceApplication()
        .AddArtificialIntelligenceInfrastructure(builder.Configuration)
        .AddArtificialIntelligenceApi();
}

// Módulo ARCA (ADR 0023). Para quitarlo: este bloque, los using marcados y docs/guides/quitar-arca.md.
// Su anillo externo es obligatorio, como el de IA; el certificado de la empresa no.
if (moduleSwitches.IsModuleEnabled("Arca"))
{
    builder.Services
        .AddArcaApplication()
        .AddArcaInfrastructure(builder.Configuration)
        .AddArcaApi();
}

// Módulo Soporte (ADR 0036). Para quitarlo: este bloque, los using marcados y docs/guides/quitar-soporte.md.
// Apagado sin Helpdesk:Jira:BaseUrl, como WhatsApp sin su número: la app arranca igual.
if (moduleSwitches.IsModuleEnabled("Helpdesk"))
{
    builder.Services
        .AddHelpdeskApplication()
        .AddHelpdeskInfrastructure(builder.Configuration)
        .AddHelpdeskApi();
}

// Optional business forms module: draft authoring and recovery.
if (moduleSwitches.IsModuleEnabled("BusinessForms"))
{
    builder.Services
        .AddBusinessFormsApplication()
        .AddBusinessFormsInfrastructure(builder.Configuration)
        .AddBusinessFormsApi();
}

if (moduleSwitches.IsModuleEnabled("ExternalDatabases"))
{
    builder.Services
        .AddExternalDatabasesApplication()
        .AddExternalDatabasesInfrastructure()
        .AddExternalDatabasesApi();
}

if (moduleSwitches.IsModuleEnabled("Mcp"))
{
    builder.Services
        .AddMcpApplication()
        .AddMcpInfrastructure()
        .AddMcpApi(builder.Configuration);
}

// Código propio de una empresa (ADR 0048): sólo en su armado privado y en la instalación que lo tiene asignado. Acá no hay ninguno.
foreach (var module in PrivateModules.Where(module => moduleSwitches.IsModuleEnabled(module.Id)))
{
    module.AddServices(builder.Services, builder.Configuration);
    if (module.HasLanding)
    {
        builder.Services.AddSingleton<IClientCapabilitySource>(new PrivateLandingCapabilitySource(module.Id));
    }
}

moduleSwitches.EnsureEveryEnabledModuleIsPackaged();

var app = builder.Build();

// Tiene que ser el primer middleware: el esquema y la IP pública alimentan la redirección HTTPS, el rate limiter,
// la autenticación y la auditoría. Sólo se aceptan encabezados de proxies declarados como confiables.
app.UseForwardedHeaders();

// Primero de todo: los encabezados se escriben cuando arranca la respuesta, así que los lleva cualquier
// respuesta, incluidos los errores que arman los middlewares de más adentro.
app.UseSecurityHeaders();

// También cubre la lectura de configuración que hace el proveedor de idioma.
app.UseExceptionHandler();

// Adentro del manejador de errores, así el 500 se arma sin un cuerpo comprimido a medias, y antes de todo lo que
// escribe un cuerpo: los archivos del SPA, el index.html y el JSON de la Api.
app.UseResponseCompression();

// Las respuestas de error sin cuerpo (ruta inexistente, 405, 401/403 de la autorización) salen como ProblemDetails.
app.UseStatusCodePages();

// Los límites de todos los pedidos (N6 y EC-1): una ventana por IP para lo anónimo sin política propia y un tope de pedidos
// a la vez. Corre antes de UseRequestLocalization (cuyo fallback sin Accept-Language lee los ajustes de presentación) y
// antes de la autenticación, y después de UseStatusCodePages para que el 429 sea el ProblemDetails común.
app.UseGlobalRequestLimits();

// Localiza los errores y usa la configuración general si no hay un idioma admitido en la petición.
app.UseRequestLocalization();

// Explícitos, y no los que WebApplication agrega solo al principio del pipeline: así quedan dentro de la
// localización y de UseStatusCodePages, y el 401/403 también sale como ProblemDetails traducido.
app.UseDelegatedLogin();
app.UseAuthentication();
// Los logs del pedido llevan el id de quien pide (N10): con el traceId que ve la persona se encuentra la cuenta.
app.UseUserLogScope();
// Después de autenticación para particionar por operador; las políticas por IP conservan los pedidos anónimos.
// Después de UseStatusCodePages para que el rechazo responda ProblemDetails con retryAfter.
app.UseRateLimiter();
app.UseAuthorization();

// La base según el ambiente: salvo en Testing, primero valida las opciones (como ValidateOnStart, pero antes de tocar la
// base); Development migra y siembra; fuera de Development y Testing, no arranca con migraciones pendientes (las aplica
// el bundle) y siembra; Testing no hace nada, porque el arnés siembra después de crear el esquema.
await app.Services.InitializeDatabaseAsync(app.Environment);

if (app.Environment.IsDevelopment())
{
    app.MapOpenApiDocumentation();
}
else
{
    // Fuera de desarrollo el certificado es real: el navegador puede recordar que este origen es solo HTTPS.
    app.UseHsts();
}

app.UseHttpsRedirection();

// Después de la autenticación a propósito: el SPA es público, pero así sale dentro de UseStatusCodePages.
// El orden entre estos dos importa: un archivo que existe se sirve como archivo; el resto de las rutas del
// navegador abren el index.html.
app.UseSpaStaticFiles(moduleSwitches);
app.UseSpaFallback();

app.MapDefaultEndpoints();
app.MapProtectedHangfireDashboard();
app.MapControllers();

await app.RunAsync();
