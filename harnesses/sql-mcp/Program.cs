using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Modules.Mcp;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;

const string schema = """
    {"type":"object","properties":{
      "entity":{"type":"string","enum":["Clientes"]},
      "operation":{"type":"string","enum":["count"]},
      "field":{"type":"string","enum":["Zona","Vendedor"]},
      "value":{"type":"integer"}
    },"required":["operation","entity"],"additionalProperties":false}
    """;
const string clarify = """{"type":"object","properties":{},"additionalProperties":false}""";

if (args is not ["--live"] || !Console.IsInputRedirected) return 2;
var question = Console.ReadLine();
if (string.IsNullOrWhiteSpace(question) || question.Length > 300 || question.Any(char.IsControl)) return 2;

var stage = "configuration";
try
{
    var configuration = new ConfigurationBuilder()
        .SetBasePath(Directory.GetCurrentDirectory())
        .AddJsonFile("src/ArquitecturaBase.AppHost/appsettings.Development.json")
        .AddUserSecrets("4f8d2c1a-9b3e-4d7f-a6c5-2e1b8f9d0a47")
        .Build();
    var source = new NpgsqlConnectionStringBuilder
    {
        Host = "127.0.0.1", Port = 5433, Database = "appdb", Username = "postgres",
        Password = configuration["Parameters:postgres-password"], Pooling = false,
        Options = "-c default_transaction_read_only=on", Timeout = 5
    };
    var services = new ServiceCollection();
    services.AddLogging(logging => logging.ClearProviders());
    services.AddSingleton(TimeProvider.System);
    services.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(source.ConnectionString)
        .UseOpenIddict<Guid>().UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));
    services.AddArtificialIntelligenceInfrastructure(configuration);
    services.AddSingleton<IPrivateFileStore, NoFiles>();
    var limits = new AiAssistantLimits();
    services.AddSingleton(limits);
    await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    await using var scope = provider.CreateAsyncScope();
    var scoped = scope.ServiceProvider;
    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    stage = "connection";
    var reader = scoped.GetRequiredService<IAiConnectionReader>();
    var connection = await reader.FindAsync(timeout.Token);
    if (!connection.Enabled || connection.Provider != AiProvider.OpenAI || connection.Endpoint is not null
        || string.IsNullOrWhiteSpace(connection.ProtectedApiKey)) return 3;
    stage = "credential";
    var key = scoped.GetRequiredService<IAiSecretProtector>().Unprotect(connection.Scope, connection.ProtectedApiKey);
    if (string.IsNullOrWhiteSpace(key)) return 3;
    stage = "provider";
    var client = scoped.GetRequiredService<ILlmConversationClient>();
    var request = new LlmConversationRequest(connection.Provider, connection.Model, key, "",
        [new("user", question)],
        [new("count_clients", "Contar clientes. Opcionalmente filtrar por igualdad de un campo entero.", schema) { ValidatedByOwner = true },
         new("clarify", "Pedir una aclaración si la consulta excede los datos disponibles.", clarify) { ValidatedByOwner = true }],
        [], null, 350, limits.ProviderResponseBytes, limits.ContinuationBytes);
    var result = await client.SendAsync(request, timeout.Token);
    if (result.IsFailure || result.Value.State != "tools" || result.Value.ToolCalls.Count != 1) return 4;
    var call = result.Value.ToolCalls[0];
    stage = "validation";
    var contract = call.Name switch { "count_clients" => schema, "clarify" => clarify, _ => null };
    if (contract is null || McpToolSchema.Parse(contract)?.Accepts(call.ArgumentsJson) != true) return 4;
    if ((await reader.FindAsync(timeout.Token)).Revision != connection.Revision) return 5;
    Console.WriteLine(call.Name == "clarify" ? "clarify" : System.Text.Json.JsonSerializer.Serialize(
        System.Text.Json.JsonSerializer.Deserialize<System.Text.Json.JsonElement>(call.ArgumentsJson)));
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"SQL MCP {stage} failed ({error.GetType().Name}).");
    return 1;
}
