using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Persistence;
using JasperFx;
using JasperFx.CodeGeneration;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Wolverine.Configuration;
using Wolverine.ErrorHandling;
using Wolverine.Runtime.Handlers;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

/// <summary>
/// M4 de la revisión del 12/12 (ADR 0039, H10): ningún handler de Wolverine deja el texto de una excepción de terceros en
/// <c>wolverine_dead_letters</c> ni en el log. Recorre por reflexión todos los <c>*Handler</c> de Infrastructure, hace que el
/// servicio de cada uno lance un dato personal y lee la cola de errores, con todo lo que corre en segundo plano prendido para
/// que ningún handler quede afuera.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class MessageHandlerFailureTests(ApiFactory factory)
{
    private static readonly TimeSpan DeadLetterWait = TimeSpan.FromSeconds(60);

    // Every Wolverine handler: a public class of Infrastructure that handles one message with one call to its service (ADR 0039).
    private static readonly Type[] Handlers =
    [
        .. typeof(MessagingRegistration).Assembly.GetExportedTypes()
            .Where(type => type.IsClass && type.Name.EndsWith("Handler", StringComparison.Ordinal) && HandleMethodOf(type) is not null)
            .OrderBy(type => type.Name, StringComparer.Ordinal),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task No_handler_failure_leaves_third_party_text_in_the_error_queue_or_the_log()
    {
        Assert.NotEmpty(Handlers);
        var isolatedDb = factory.NewDatabaseConnectionString("m4_handler_failures");
        await ApiFactory.CreateSchemaAsync(isolatedDb, Ct);
        var logs = new LogCapture();
        try
        {
            await using (var host = factory.WithWebHostBuilder(builder =>
            {
                builder
                    .UseSetting("ConnectionStrings:appdb", isolatedDb)
                    .UseSetting("Email:ProcessInBackground", "true")
                    .UseSetting("Logging:LogLevel:Wolverine", "Information")
                    .UseSetting("Logging:LogLevel:ArquitecturaBase", "Information")
                    .ConfigureTestServices(services =>
                    {
                        services.AddSingleton<ILoggerProvider>(logs);
                        foreach (var service in Handlers.Select(ServiceOf))
                        {
                            services.Replace(ServiceDescriptor.Scoped(service, _ => DispatchProxy.Create(service, typeof(ThirdPartyFailure))));
                        }

                        // Straight to the error queue: in production the last retry waits 30 minutes.
                        services.ConfigureWolverine(options => options.Policies.Add(new StraightToErrorQueue()));
                    });

                foreach (var module in ApiTestModules.All)
                {
                    module.EnableBackgroundProcessing(builder);
                }
            }))
            {
                // Every handler is registered in this host, so none escapes the check.
                var registered = host.Services.GetRequiredService<HandlerGraph>().Chains
                    .SelectMany(chain => chain.Handlers)
                    .Select(call => call.HandlerType)
                    .Where(type => type.Assembly == typeof(MessagingRegistration).Assembly)
                    .Select(type => type.Name)
                    .Distinct()
                    .Order(StringComparer.Ordinal);
                Assert.Equal(Handlers.Select(type => type.Name), registered);

                await using (var scope = host.Services.CreateAsyncScope())
                {
                    var outbox = scope.ServiceProvider.GetRequiredService<IMessageOutbox>();
                    await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
                    {
                        foreach (var handler in Handlers)
                        {
                            outbox.Publish(MessageFor(handler));
                        }

                        return Task.FromResult(Result.Success());
                    }, CommitPolicy.OnSuccess, Ct);
                }

                var deadLetters = await WaitForDeadLettersAsync(isolatedDb);

                // Each failure keeps only its type: the text and the stack of the third party stay out of the row.
                Assert.All(deadLetters, row =>
                {
                    Assert.EndsWith("SanitizedMessageException", row.ExceptionType, StringComparison.Ordinal);
                    Assert.Equal("Message handling failed with InvalidOperationException.", row.ExceptionMessage);
                });
            }

            Assert.DoesNotContain(logs.Entries, entry => entry.Contains(ThirdPartyFailure.PersonalData, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await DropDatabaseAsync(isolatedDb);
        }
    }

    private static MethodInfo? HandleMethodOf(Type handler) =>
        handler.GetMethod("HandleAsync", BindingFlags.Public | BindingFlags.Instance)
        ?? handler.GetMethod("Handle", BindingFlags.Public | BindingFlags.Instance);

    // The one service a handler injects (ADR 0039: a handler injects a service interface and makes a single call).
    private static Type ServiceOf(Type handler) =>
        Assert.Single(Assert.Single(handler.GetConstructors()).GetParameters()).ParameterType;

    // Messages carry only ids, enums or numbers: their defaults are enough to reach the handler.
    private static object MessageFor(Type handler)
    {
        var messageType = HandleMethodOf(handler)!.GetParameters()[0].ParameterType;
        var constructor = messageType.GetConstructors().OrderBy(candidate => candidate.GetParameters().Length).First();
        return constructor.Invoke(
        [
            .. constructor.GetParameters().Select(parameter => parameter.HasDefaultValue
                ? parameter.DefaultValue
                : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType) : null),
        ]);
    }

    private static async Task<IReadOnlyList<DeadLetter>> WaitForDeadLettersAsync(string connectionString)
    {
        var expected = Handlers.Select(handler => HandleMethodOf(handler)!.GetParameters()[0].ParameterType.Name).ToHashSet();
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var rows = await ReadDeadLettersAsync(connectionString);
            var arrived = rows.Select(row => row.MessageType[(row.MessageType.LastIndexOfAny(['.', '+']) + 1)..]).ToHashSet();
            if (expected.IsSubsetOf(arrived))
            {
                return rows;
            }

            Assert.True(waited.Elapsed < DeadLetterWait,
                $"Missing in the error queue after {DeadLetterWait}: {string.Join(", ", expected.Except(arrived))}.");
            await Task.Delay(TimeSpan.FromMilliseconds(200), Ct);
        }
    }

    private static async Task<IReadOnlyList<DeadLetter>> ReadDeadLettersAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "SELECT message_type, exception_type, exception_message FROM wolverine.wolverine_dead_letters", connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        List<DeadLetter> rows = [];
        while (await reader.ReadAsync(Ct))
        {
            rows.Add(new DeadLetter(
                reader.GetString(0),
                reader.IsDBNull(1) ? string.Empty : reader.GetString(1),
                reader.IsDBNull(2) ? string.Empty : reader.GetString(2)));
        }

        return rows;
    }

    private static async Task DropDatabaseAsync(string connection)
    {
        var builder = new DbContextOptionsBuilder<ApplicationDbContext>();
        builder.UseNpgsql(connection);
        builder.UseOpenIddict<Guid>();
        await using var db = new ApplicationDbContext(builder.Options);
        await db.Database.EnsureDeletedAsync(Ct);
    }

    private sealed record DeadLetter(string MessageType, string ExceptionType, string ExceptionMessage);

    // A chain rule comes before the global one, so every failure goes to the error queue without the production retries.
    private sealed class StraightToErrorQueue : IHandlerPolicy
    {
        public void Apply(IReadOnlyList<HandlerChain> chains, GenerationRules rules, IServiceContainer container)
        {
            foreach (var chain in chains)
            {
                chain.OnAnyException().MoveToErrorQueue();
            }
        }
    }

    private sealed class LogCapture : ILoggerProvider
    {
        public ConcurrentQueue<string> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CategoryLogger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class CategoryLogger(LogCapture capture, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                capture.Entries.Enqueue($"{category} {logLevel}: {formatter(state, exception)} {exception}");
        }
    }
}

/// <summary>
/// El servicio de un handler que falla con el texto de un tercero, como una excepción de Npgsql o de un cliente HTTP que trae un
/// correo. Es un <see cref="DispatchProxy"/> para no escribir a mano los métodos de cada interfaz; es pública y no está sellada
/// porque el proxy se arma heredando de ella, como FailingApplicationManager.
/// </summary>
public class ThirdPartyFailure : DispatchProxy
{
    public const string PersonalData = "secreto@ejemplo.com";

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        throw new InvalidOperationException($"Third party rejected {PersonalData}");
}
