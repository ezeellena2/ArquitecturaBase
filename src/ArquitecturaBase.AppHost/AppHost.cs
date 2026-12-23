using Aspire.Hosting.DevTunnels;

var builder = DistributedApplication.CreateBuilder(args);

// Un armado privado se levanta como una instalación (ADR 0048), con sus datos aparte: los de la aplicación pública no se tocan,
// ni chocan con su contenedor de Postgres, que sigue vivo en el 5433.
var installation = builder.Configuration["Installation:Id"];
var volumes = installation is null ? "arquitecturabase" : $"arquitecturabase-{installation}";

// Contraseña fija (Parameters:postgres-password). La usa también DBeaver.
var postgresPassword = builder.AddParameter("postgres-password", secret: true);

// Puerto fijo 5433 (el 5432 lo usa el PostgreSQL local), contenedor persistente y volumen con nombre.
var postgres = builder.AddPostgres("postgres", password: postgresPassword, port: installation is null ? 5433 : null)
    .WithDataVolume($"{volumes}-pgdata")
    .WithLifetime(ContainerLifetime.Persistent);

var appDb = postgres.AddDatabase("appdb");
var cache = builder.AddRedis("cache").WithImageTag("8.6")
    .WithArgs("--maxmemory", "256mb", "--maxmemory-policy", "allkeys-lru");

var api = builder.AddProject<Projects.ArquitecturaBase_Api>("api")
    .WithReference(appDb)
    .WaitFor(appDb)
    .WithReference(cache)
    .WaitFor(cache)
    .WithUrlForEndpoint("https", _ => new() { Url = "/swagger", DisplayText = "Swagger UI" });

// Identidad estable de la instalación local. Cada entorno remoto debe asignar su propia identidad.
if (builder.ExecutionContext.IsRunMode)
{
    if (builder.Configuration["Messaging:Transport"] is { } transport &&
        !string.Equals(transport, "RabbitMQ", StringComparison.OrdinalIgnoreCase))
        throw new InvalidOperationException("Only RabbitMQ is supported.");

    var rabbit = builder.AddRabbitMQ("rabbitmq").WithImageTag("4.4.2")
        .WithEnvironment("RABBITMQ_NODENAME", "rabbit@localhost")
        .WithDataVolume($"{volumes}-rabbitmq").WithLifetime(ContainerLifetime.Persistent);
    api.WithReference(rabbit).WaitFor(rabbit)
        .WithEnvironment("Messaging__Origin", "2d35658e-5c83-4819-9587-742bd3456174");
}

// Local emulator only. Aspire provisions the private container before the API starts.
// Cloud credentials remain API configuration; the AppHost never provisions production storage.
if (builder.ExecutionContext.IsRunMode && !string.Equals(builder.Configuration["Azurite:Enabled"], "false", StringComparison.OrdinalIgnoreCase))
{
    var storage = builder.AddAzureStorage("storage").RunAsEmulator(emulator => emulator.WithDataVolume($"{volumes}-files"));
    var content = storage.AddBlobContainer("files", "files-content");
    api.WithEnvironment("FileStorage__Enabled", "true")
       .WithEnvironment("FileStorage__CredentialMode", "ConnectionString")
       .WithEnvironment("FileStorage__ContentContainer", "files-content")
       .WithEnvironment("FileStorage__ConnectionString", storage.AddBlobs("blobs").Resource.ConnectionStringExpression)
       .WaitFor(content);
}

// El SPA vive en otro repo. El navegador habla solo con este origen y Vite reenvía a la Api (sección 5.1).
builder.AddViteApp("front", "../../../ArquitecturaBaseFront")
    .WithNpm()
    .WithReference(api)
    .WaitFor(api)
    .WithHttpsEndpoint(port: 5173, env: "PORT", isProxied: false)
    .WithHttpsDeveloperCertificate();

// Túnel para que Meta le pegue al webhook de WhatsApp en local (spec de WhatsApp, sección 16). Viene apagado, así
// aspire run no le pide la CLI devtunnel a quien no la usa; se prende con DevTunnel:Enabled en los user-secrets del
// AppHost. Mientras está prendido, la Api queda en internet: se prende para probar y se apaga al terminar (aspire stop).
if (bool.TryParse(builder.Configuration["DevTunnel:Enabled"], out var devTunnelEnabled) && devTunnelEnabled)
{
    // La región fija hace que la URL sea siempre la misma, así Meta se configura una sola vez: sin región, el túnel se
    // puede crear de nuevo en otra, según el ping, y la URL cambia. El id no va fijo en el código porque es parte de
    // la dirección pública y es único entre todos los usuarios de Dev Tunnels: uno escrito acá chocaría con otra copia
    // de la plantilla y sería fácil de adivinar. Sin DevTunnel:TunnelId, la integración usa uno propio por máquina
    // (sale de la ruta del AppHost), que tampoco cambia entre arranques.
    var devTunnelOptions = new DevTunnelOptions { Region = DevTunnelRegion.BrazilSouth };
    var devTunnelId = builder.Configuration["DevTunnel:TunnelId"];

    // Solo el endpoint https de la Api: ni el http, ni el front, ni Postgres. El acceso anónimo va en ese puerto y no
    // en todo el túnel, porque Meta no inicia sesión.
    builder
        .AddDevTunnel(
            "tunnel",
            tunnelId: string.IsNullOrWhiteSpace(devTunnelId) ? null : devTunnelId,
            options: devTunnelOptions)
        .WithReference(api.GetEndpoint("https"), allowAnonymous: true);
}

builder.Build().Run();
