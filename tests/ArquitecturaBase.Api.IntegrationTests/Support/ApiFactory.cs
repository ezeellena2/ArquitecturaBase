using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Widgets;
using ArquitecturaBase.Application;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using OpenIddict.Server;
using OpenIddict.Validation.AspNetCore;
using Testcontainers.PostgreSql;
using Testcontainers.Redis;
using InfrastructureSetup = ArquitecturaBase.Infrastructure.DependencyInjection;
using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using Microsoft.Extensions.Configuration;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

/// <summary>
/// La Api real contra un Postgres en contenedor, con un reloj controlable, los emails en memoria y las features de
/// prueba (entidad Widget y controllers /test) que existen solo en este proyecto. Un módulo opcional suma su
/// configuración y servicios mediante IApiTestModule, en su carpeta Modules/&lt;M&gt;. La factory puede
/// conservar estado propio en una parte de esta clase; sin la carpeta desaparece la contribución.
/// </summary>
public sealed partial class ApiFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    /// <summary>Recibe el rol Admin al crearse (Seed:AdminEmail).</summary>
    public const string AdminEmail = "admin@arquitecturabase.test";

    public const string WebRedirectUri = "https://localhost/auth/callback";
    public const string PostLogoutRedirectUri = "https://localhost/login";

    /// <summary>Clave HMAC de los tests: los bytes 0 a 31 en base64. Nunca se usa fuera de los tests.</summary>
    public const string TestHashKey = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=";

    /// <summary>El index.html del SPA de mentira: lo devuelve el fallback en las rutas del navegador.</summary>
    public const string SpaMarker = "<!doctype html><title>spa</title>";

    /// <summary>La página del iframe de renovación silenciosa, que se sirve como archivo estático.</summary>
    public const string SilentRenewMarker = "<!doctype html><title>silent-renew</title>";

    /// <summary>Un asset con hash, como los que genera Vite: nunca tiene que caer en el index.html.</summary>
    public const string AssetMarker = "export const marker = 'asset';";

    // La misma imagen que usa Aspire 13.6.5.
    private readonly PostgreSqlContainer _postgres;
    private readonly RabbitScenario _rabbit = new();
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Guid> _origins = new();
    private readonly RedisContainer _redis = new RedisBuilder("redis:8.6").Build();

    // Las claves de un despliegue, una vez por proceso. En «Testing» cada host generaba tres RSA (las dos efímeras de
    // OpenIddict, en su primer pedido, y el certificado de Data Protection): eran casi los 3 s de CPU de levantar un host, y
    // la corrida levanta cientos. Además, un host no podía leer las claves de Data Protection que otro guardó en la base.
    private static readonly Lazy<RsaSecurityKey> TokenEncryptionKey = new(CreateRsaKey);
    private static readonly Lazy<RsaSecurityKey> TokenSigningKey = new(CreateRsaKey);
    private static readonly Lazy<string> DataProtectionCertificate = new(CreateCertificate);

    /// <summary>Raíz web de los tests: un SPA de mentira, para probar el fallback sin el build del front.</summary>
    private readonly string _webRoot = Directory.CreateTempSubdirectory("arquitecturabase-wwwroot").FullName;

    public ApiFactory() : this(CreatePostgreSqlBuilder().Build()) { }

    /// <summary>
    /// El PostgreSQL de todas las pruebas, con el JIT apagado como en Azure: con el JIT, una consulta grande tardaba segundos
    /// sólo en compilarse y cortaba por timeout pruebas que en Azure tardan milisegundos. <c>WithCommand</c> suma este
    /// argumento a los que ya pone el módulo de Testcontainers y a los que agregue quien lo use.
    /// </summary>
    internal static PostgreSqlBuilder CreatePostgreSqlBuilder() => new PostgreSqlBuilder("postgres:18.3").WithCommand("-c", "jit=off");

    internal ApiFactory(PostgreSqlContainer postgres)
    {
        _postgres = postgres;
        // OpenIddict exige HTTPS y la cookie de Identity es Secure. Las redirecciones se leen, no se siguen.
        ClientOptions.BaseAddress = new Uri("https://localhost");
        ClientOptions.AllowAutoRedirect = false;
    }

    // Arranca en la hora real, truncada a segundos (Postgres guarda microsegundos y algunos tests comparan igualdad).
    // Con una fecha fija, el CookieContainer del cliente descartaría la cookie de sesión cuando la fecha real pase
    // su vencimiento de 30 días, y los tests que usan la sesión fallarían solos.
    public FakeTimeProvider Clock { get; } = new(StartOfTestClock());

    public CapturingEmailSender EmailSender { get; } = new();
    private readonly EphemeralDataProtectionProvider _testProtection = new();

    /// <summary>Abre una sesión aislada por flujo asíncrono para contar y auditar comandos SQL de EF Core.</summary>
    public SqlCaptureSession CaptureSqlCommands()
    {
        _ = Services;
        return SqlCommandCounterInterceptor.StartCapture();
    }

    public string ConnectionString => _postgres.GetConnectionString();
    public string RedisConnectionString => _redis.GetConnectionString();

    /// <summary>Cadena de conexión a una base nueva y vacía en el mismo contenedor. EF la crea al migrar.</summary>
    public string NewDatabaseConnectionString(string prefix) =>
        new NpgsqlConnectionStringBuilder(ConnectionString)
        {
            Database = prefix + "_" + Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture)[..8],
        }.ConnectionString;

    internal Task StartContainersAsync(CancellationToken cancellationToken) =>
        Task.WhenAll(_postgres.StartAsync(cancellationToken), _redis.StartAsync(cancellationToken), _rabbit.Broker.StartAsync(cancellationToken));

    public async ValueTask InitializeAsync()
    {
        await StartContainersAsync(CancellationToken.None);

        await CreateSchemaAsync(ConnectionString, CancellationToken.None);

        // Los mismos datos base que en desarrollo: roles, permisos y el cliente "web".
        await Services.SeedDatabaseAsync();
    }

    // La API arranca después de migrar. El contexto de migración usa el modelo real, sin las tablas del arnés.
    internal static ApplicationDbContext CreateMigrationContext(string connectionString) =>
        new(DatabaseOptions(connectionString));

    private static DbContextOptions<ApplicationDbContext> DatabaseOptions(string connectionString)
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>();
        options.UseNpgsql(connectionString);
        options.UseOpenIddict<Guid>();
        return options.Options;
    }

    /// <summary>
    /// Crea el modelo de prueba y las piezas SQL que EF no genera mediante EnsureCreated.
    /// </summary>
    public static async Task CreateSchemaAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var schema = new TestDbContext(DatabaseOptions(connectionString));
        await EnsureTestSchemaAsync(schema, cancellationToken);
    }

    /// <summary>
    /// Borra una base de <see cref="NewDatabaseConnectionString"/> después de cerrar sus hosts, con las conexiones que le
    /// queden. Npgsql guarda las conexiones libres de cada cadena 5 minutos, y un host con el trabajo de fondo de todos los
    /// módulos abre decenas: sin borrarla, llenaban las 100 del contenedor y los tests siguientes de la colección no podían
    /// conectarse (53300). Va en un finally, para que una falla del test no se lleve también a los siguientes.
    /// </summary>
    public static async Task DeleteDatabaseAsync(string connectionString)
    {
        await using (var pooled = new NpgsqlConnection(connectionString))
        {
            NpgsqlConnection.ClearPool(pooled);
        }

        await using var schema = new TestDbContext(DatabaseOptions(connectionString));
        await schema.Database.EnsureDeletedAsync();
    }

    internal static async Task<bool> EnsureTestSchemaAsync(ApplicationDbContext schema, CancellationToken cancellationToken)
    {
        var created = await schema.Database.EnsureCreatedAsync(cancellationToken);
        if (created)
        {
            await RabbitScenario.InstallAsync(schema.Database.GetConnectionString()!, cancellationToken);
            foreach (var module in ApiTestModules.All) await module.ConfigureSchemaAsync(schema, cancellationToken);
            if (schema is TestDbContext { Startup: { } startup }) await startup.StartAsync(cancellationToken);
        }
        return created;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _postgres.DisposeAsync();
        await _redis.DisposeAsync();
        await _rabbit.DisposeAsync();

        Directory.Delete(_webRoot, recursive: true);
    }

    public async Task<T> ExecuteDbContextAsync<T>(Func<ApplicationDbContext, Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        await using var scope = Services.CreateAsyncScope();

        return await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    /// <summary>Como la sobrecarga genérica, para una acción que no devuelve nada.</summary>
    public async Task ExecuteDbContextAsync(Func<ApplicationDbContext, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        await using var scope = Services.CreateAsyncScope();

        await action(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    public async Task<T> ExecuteScopeAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        await using var scope = Services.CreateAsyncScope();

        return await action(scope.ServiceProvider);
    }

    /// <summary>Como la sobrecarga genérica, para una acción que no devuelve nada.</summary>
    public async Task ExecuteScopeAsync(Func<IServiceProvider, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        await using var scope = Services.CreateAsyncScope();

        await action(scope.ServiceProvider);
    }

    /// <summary>
    /// Prepara datos como lo haría un caso de uso: en un scope nuevo y dentro de un límite real
    /// (IUnitOfWork.ExecuteInTransactionAsync con OnSuccess). Las escrituras de cuentas y de roles exigen esa transacción,
    /// así que fuera de acá lanzan. Si la acción lanza, no queda nada y la excepción sale tal cual, salvo un 23505 que
    /// escapa, que sale como UniqueConstraintViolationException, igual que en producción.
    /// </summary>
    public async Task<T> InTransactionAsync<T>(Func<IServiceProvider, Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        await using var scope = Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var value = default(T)!;

        await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            async _ =>
            {
                value = await action(services);

                return Result.Success();
            },
            CommitPolicy.OnSuccess,
            TestContext.Current.CancellationToken);

        return value;
    }

    /// <inheritdoc cref="InTransactionAsync{T}(Func{IServiceProvider, Task{T}})"/>
    public async Task InTransactionAsync(Func<IServiceProvider, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        await using var scope = Services.CreateAsyncScope();
        var services = scope.ServiceProvider;

        await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
            async _ =>
            {
                await action(services);

                return Result.Success();
            },
            CommitPolicy.OnSuccess,
            TestContext.Current.CancellationToken);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // "Testing": no aplica migraciones, no siembra al arrancar ni mapea OpenAPI (DatabaseInitialization y Program.cs).
        // El seed lo corre InitializeAsync de acá, después de crear el esquema.
        builder.UseEnvironment("Testing");
        _rabbit.Configure(builder);

        // La registración del DbContext de producción lee la cadena de conexión de acá.
        builder.UseSetting($"ConnectionStrings:{InfrastructureSetup.DatabaseConnectionName}", _postgres.GetConnectionString());
        builder.UseSetting("ConnectionStrings:cache", _redis.GetConnectionString());

        builder.UseSetting("Authentication:LoginCode:HashKey", TestHashKey);

        // Data Protection cifra sus claves con el certificado de un despliegue, el mismo para todos los hosts del proceso.
        builder.UseSetting("Authentication:Certificates:DataProtection:Base64", DataProtectionCertificate.Value);

        // Sin espera entre pedidos ni límite por email: muchos tests piden códigos seguidos para el mismo email.
        // LoginCodeEndpointsTests prueba esos límites con una Api aparte (WithWebHostBuilder).
        builder.UseSetting("Authentication:LoginCode:ResendCooldownSeconds", "0");
        builder.UseSetting("Authentication:LoginCode:MaxRequestsPerWindow", "100");

        // El origen público del botón de las invitaciones por correo. Es el mismo que
        // OpenIddict ya deducía del pedido (la dirección base del cliente de los tests), así que los tokens no cambian.
        builder.UseSetting("Authentication:Issuer", "https://localhost/");

        builder.UseSetting("Authentication:Clients:Web:RedirectUris:0", WebRedirectUri);
        builder.UseSetting("Authentication:Clients:Web:PostLogoutRedirectUris:0", PostLogoutRedirectUri);

        // Bajo TestServer no hay IP remota: todos los tests caen en la misma partición del rate limiter.
        builder.UseSetting("RateLimiting:LoginCodePermitLimit", "100000");
        builder.UseSetting("RateLimiting:LoginVerifyPermitLimit", "100000");
        builder.UseSetting("RequestLimits:AnonymousPermitLimit", "1000000");

        // Sin validación de SMTP: los emails quedan en memoria (EmailSender).
        builder.UseSetting("Email:Delivery", "PickupDirectory");

        // N7: la corrida entera manda miles de correos con el mismo reloj, y el administrador del arnés invita en muchos
        // tests. Los topes diarios del correo se prueban con una Api aparte (EmailQuotaEndpointsTests).
        builder.UseSetting("Email:DailyLimit", "1000000");
        builder.UseSetting("Email:DailyCodeLimitPerAddress", "1000000");
        builder.UseSetting("Email:DailyProfileCodeLimitPerAccount", "1000000");
        builder.UseSetting("Email:DailyInvitationLimitPerAdministrator", "1000000");

        // N16 y MW6: las limpiezas y el servidor de Hangfire quedan apagados por defecto; los prenden los tests de jobs.
        builder.UseSetting("IdentityRetention:RunInBackground", "false");
        builder.UseSetting("Hangfire:RunServerInBackground", "false");

        builder.UseSetting("Seed:AdminEmail", AdminEmail);

        // El arnés arranca abierto: casi todos los tests de las fases 1 a 3 ingresan con un correo nuevo y esperan
        // que la cuenta se cree sola. Los tests del modo de registro lo cambian con RegistrationModeScope, y el
        // valor por defecto (InviteOnly) se prueba sobre bases vacías en SystemSettingsSeedTests.
        builder.UseSetting("Registration:Mode", "Open");

        // Google prendido, con un cliente de mentira: la plantilla lo trae apagado (B1), y los datos reales de una
        // instalación nunca llegan a los tests.
        builder.UseSetting("Authentication:Google:ClientId", "test-google-client-id.apps.googleusercontent.com");
        builder.UseSetting("Authentication:Google:ClientSecret", "test-google-client-secret");

        // El SPA de mentira: el index.html que devuelve el fallback, la página del iframe de renovación y un asset
        // con hash. Alcanza para probar el hosting sin compilar el front.
        File.WriteAllText(Path.Combine(_webRoot, "index.html"), SpaMarker);
        File.WriteAllText(Path.Combine(_webRoot, "silent-renew.html"), SilentRenewMarker);
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets"));
        File.WriteAllText(Path.Combine(_webRoot, "assets", "main.js"), AssetMarker);
        Directory.CreateDirectory(Path.Combine(_webRoot, "assets", "modules", "Windmill"));
        File.WriteAllText(Path.Combine(_webRoot, "assets", "modules", "Windmill", "Landing.js"), AssetMarker);
        builder.UseWebRoot(_webRoot);

        ConfigureModuleSettings(builder);

        builder.ConfigureTestServices(services =>
        {
            // Permite que AsyncLocal (SqlCommandCounterInterceptor) cruce HttpClient -> TestServer en el mismo flujo async.
            services.Configure<TestServerOptions>(options => options.PreserveExecutionContext = true);

            // WithWebHostBuilder puede cambiar la base después de ConfigureWebHost. Elegir su origen
            // con la conexión final para que un host de prueba no consuma mensajes de otra base.
            services.Replace(ServiceDescriptor.Singleton(provider =>
            {
                var configuration = provider.GetRequiredService<IConfiguration>();
                var connection = configuration.GetConnectionString(InfrastructureSetup.DatabaseConnectionName)!;
                var database = new NpgsqlConnectionStringBuilder(connection).Database!;
                var origin = _origins.GetOrAdd(database, _ => Guid.NewGuid());
                return new DispatchStore(connection, origin, provider.GetServices<DispatchRoute>(), TimeProvider.System,
                    provider.GetServices<ArquitecturaBase.Infrastructure.Jobs.ScheduleInput>());
            }));

            // Algunos tests de migraciones abren un host antes de crear las tablas.
            var dispatch = services.Single(service => service.ServiceType == typeof(IHostedService)
                && service.ImplementationFactory?.Method.ReturnType == typeof(RabbitDispatch));
            services.AddSingleton<TestDispatchStartup>();
            services[services.IndexOf(dispatch)] = ServiceDescriptor.Singleton<IHostedService>(provider =>
                provider.GetRequiredService<TestDispatchStartup>());

            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);

            // Las claves de OpenIddict del proceso en lugar de las efímeras de cada host, que así nunca llegan a generarse.
            services.Configure<OpenIddictServerOptions>(options =>
            {
                options.EncryptionCredentials.Clear();
                options.SigningCredentials.Clear();
            });
            services.AddOpenIddict().AddServer(server => server.AddEncryptionKey(TokenEncryptionKey.Value).AddSigningKey(TokenSigningKey.Value));

            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(EmailSender);

            // Claves en memoria: las de Postgres se leen al arrancar el host, antes de que exista el esquema.
            services.AddDataProtection().UseEphemeralDataProtectionProvider();
            services.AddSingleton<IDataProtectionProvider>(_testProtection);

            // Mismas opciones que producción (Npgsql, interceptores, OpenIddict); solo cambia el tipo de contexto,
            // que suma la tabla de Widgets.
            services.Replace(ServiceDescriptor.Scoped<ApplicationDbContext>(serviceProvider =>
                new TestDbContext(serviceProvider.GetRequiredService<DbContextOptions<ApplicationDbContext>>())
                {
                    Startup = serviceProvider.GetRequiredService<TestDispatchStartup>(),
                }));

            services.AddApplicationValidatorsFromAssembly(typeof(ApiFactory).Assembly);
            services.AddScoped<IWidgetTestService, WidgetTestService>();
            services.AddSingleton<TestFeatures.Messaging.WidgetTouchedProbe>();
            services.AddNotification<WidgetTouched, WidgetTouchedHandler>("widget-touched", true,
                static (handler, message, _) =>
                {
                    handler.Handle(message);
                    return Task.CompletedTask;
                });
            services.AddControllers().ConfigureApplicationPartManager(parts =>
                parts.ApplicationParts.Add(new TestControllerApplicationPart()));

            // Con el header X-Test-UserId, el usuario de prueba; sin él, la validación real de OpenIddict.
            services.AddAuthentication(TestAuthHandler.PolicySchemeName)
                .AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(TestAuthHandler.SchemeName, _ => { })
                .AddPolicyScheme(TestAuthHandler.PolicySchemeName, TestAuthHandler.PolicySchemeName, options =>
                    options.ForwardDefaultSelector = context =>
                        context.Request.Headers.ContainsKey(TestAuthHandler.UserIdHeader)
                            ? TestAuthHandler.SchemeName
                            : OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);

            ConfigureModuleServices(services);
        });
    }

    /// <summary>La configuración de los tests para cada módulo (sus claves de appsettings).</summary>
    private static void ConfigureModuleSettings(IWebHostBuilder builder)
    {
        foreach (var module in ApiTestModules.All) module.ConfigureSettings(builder);
    }

    /// <summary>Los reemplazos de los tests para cada módulo (sus colas y clientes sin red).</summary>
    private void ConfigureModuleServices(IServiceCollection services)
    {
        var permissionSources = services.Where(service => service.ServiceType == typeof(IPermissionCatalogSource))
            .Select(service => service.ImplementationType?.Namespace)
            .ToArray();
        foreach (var module in ApiTestModules.All)
        {
            var moduleName = module.GetType().Namespace!.Split('.')[^1];
            var namespacePrefix = $"ArquitecturaBase.Application.Modules.{moduleName}.";
            if (permissionSources.Any(source => source?.StartsWith(namespacePrefix, StringComparison.Ordinal) == true))
            {
                module.ConfigureServices(this, services);
            }
        }
    }

    private static RsaSecurityKey CreateRsaKey()
    {
        var rsa = RSA.Create(2048);
        // RSA genera la clave recién cuando se usa por primera vez: acá, una sola vez por proceso.
        _ = rsa.ExportParameters(includePrivateParameters: true);
        return new RsaSecurityKey(rsa);
    }

    private static string CreateCertificate()
    {
        using var rsa = RSA.Create(2048);
        var now = TimeProvider.System.GetUtcNow();
        var request = new CertificateRequest("CN=ArquitecturaBase tests", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(now.AddDays(-1), now.AddYears(1));
        return Convert.ToBase64String(certificate.Export(X509ContentType.Pfx));
    }

    private static DateTimeOffset StartOfTestClock()
    {
        var now = TimeProvider.System.GetUtcNow();

        return new DateTimeOffset(now.Ticks - (now.Ticks % TimeSpan.TicksPerSecond), TimeSpan.Zero);
    }
}
