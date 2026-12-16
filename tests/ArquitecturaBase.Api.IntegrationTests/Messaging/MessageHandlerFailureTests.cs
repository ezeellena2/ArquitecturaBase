using System.Collections.Concurrent;
using System.Reflection;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

/// <summary>Se recorren todos los handlers y se comprueba que las fallas se guarden sin datos de terceros.</summary>
[Collection(ApiTestGroup.Name)]
public sealed class MessageHandlerFailureTests(ApiFactory factory)
{
    private static readonly TimeSpan DeadLetterWait = TimeSpan.FromSeconds(60);

    // Every dispatch handler: a public class of Infrastructure that handles one message with one call to its service (ADR 0039).
    private static readonly Type[] Handlers =
    [
        .. typeof(MessagingRegistration).Assembly.GetExportedTypes()
            .Where(type => type.IsClass && type.Name.EndsWith("Handler", StringComparison.Ordinal) && HandleMethodOf(type) is not null)
            .OrderBy(type => type.Name, StringComparer.Ordinal),
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Rabbit_routes_every_installed_handler_and_drains_multiple_pages_including_retry_and_delayed_continuation()
    {
        var db = factory.NewDatabaseConnectionString("rabbit_all");
        try
        {
            await ApiFactory.CreateSchemaAsync(db, Ct);
            var probe = new RetryingEmailRound();
            await using var host = factory.WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ConnectionStrings:appdb", db)
                    .UseSetting("Hangfire:RunServerInBackground", "true")
                    .ConfigureTestServices(services =>
                    {
                        services.Replace(ServiceDescriptor.Singleton<IEmailDeliveryRoundService>(probe));
                        services.Replace(ServiceDescriptor.Singleton(TimeProvider.System));
                    });
                foreach (var module in ApiTestModules.All) module.EnableBackgroundProcessing(builder);
            });
            var routes = host.Services.GetServices<DispatchRoute>().Where(route => route.MessageType != typeof(WidgetTouched)).ToDictionary(route => route.MessageType);
            Assert.Equal(Handlers.Length, routes.Count);
            Assert.All(routes.Values, route => Assert.True(route.Consume, route.Name));
            var messages = Handlers.Select(MessageFor).ToArray();
            var repeated = messages.First(message => routes[message.GetType()].Partitions > 1);
            const int extra = 132;
            await using (var scope = host.Services.CreateAsyncScope())
            {
                var outbox = scope.ServiceProvider.GetRequiredService<IMessageOutbox>();
                await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
                {
                    foreach (var message in messages) outbox.Publish(message);
                    for (var index = 0; index < extra; index++) outbox.Publish(repeated);
                    return Task.FromResult(Result.Success());
                }, CommitPolicy.OnSuccess, Ct);
            }

            await using var connection = new NpgsqlConnection(db);
            await connection.OpenAsync(Ct);
            await using var receipts = new NpgsqlCommand("""
                SELECT count(*) FILTER (WHERE completed_at IS NOT NULL AND published_at IS NOT NULL),
                       count(*) FILTER (WHERE failure IS NOT NULL), count(*) FILTER (WHERE attempt > 0),
                       count(*) FILTER (WHERE completed_at < due_at), count(DISTINCT queue)
                FROM dispatch.events
                """, connection);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            while (true)
            {
                await using var reader = await receipts.ExecuteReaderAsync(timeout.Token);
                Assert.True(await reader.ReadAsync(timeout.Token));
                Assert.Equal(0, reader.GetInt64(1));
                Assert.InRange(reader.GetInt64(2), 0, 1);
                Assert.Equal(0, reader.GetInt64(3));
                if (reader.GetInt64(0) >= messages.Length + extra + 3 && probe.Calls == 4)
                {
                    Assert.Equal(1, reader.GetInt64(2));
                    Assert.Equal(routes.Count, reader.GetInt64(4));
                    break;
                }
                await Task.Delay(200, timeout.Token);
            }
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(db);
        }
    }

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
                    .UseSetting("Logging:LogLevel:RabbitMQ", "Information")
                    .UseSetting("Hangfire:RunServerInBackground", "true")
                    .UseSetting("Logging:LogLevel:ArquitecturaBase", "Information")
                    .ConfigureTestServices(services =>
                    {
                        services.AddSingleton<ILoggerProvider>(logs);
                        foreach (var service in Handlers.Select(ServiceOf))
                        {
                            services.Replace(ServiceDescriptor.Scoped(service, _ => DispatchProxy.Create(service, typeof(ThirdPartyFailure))));
                        }

                    });

                foreach (var module in ApiTestModules.All)
                {
                    module.EnableBackgroundProcessing(builder);
                }
            }))
            {
                var routes = host.Services.GetServices<DispatchRoute>().ToDictionary(route => route.MessageType);
                await using var connection = new NpgsqlConnection(isolatedDb);
                await connection.OpenAsync(Ct);
                var ids = new List<Guid>();
                // Ingresar al último intento para probar la cuarentena real sin esperar los 30 minutos previos.
                foreach (var handler in Handlers)
                {
                    var message = MessageFor(handler);
                    var route = routes[message.GetType()];
                    Assert.True(route.Consume, route.Name);
                    await using var enqueue = new NpgsqlCommand("""
                        SELECT dispatch.enqueue(origin, $1, $2::jsonb, clock_timestamp(), 5) FROM dispatch.installation
                        """, connection);
                    enqueue.Parameters.AddWithValue(route.Queue(route.Partition(message)));
                    enqueue.Parameters.AddWithValue(System.Text.Json.JsonSerializer.Serialize(message));
                    ids.Add(Assert.IsType<Guid>(await enqueue.ExecuteScalarAsync(Ct)));
                }

                await using var failed = new NpgsqlCommand("""
                    SELECT count(*) FROM dispatch.events WHERE id = ANY($1) AND completed_at IS NOT NULL
                        AND failure = 'InvalidOperationException' AND position($2 in payload::text) = 0
                    """, connection);
                failed.Parameters.AddWithValue(ids.ToArray());
                failed.Parameters.AddWithValue(ThirdPartyFailure.PersonalData);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                deadline.CancelAfter(DeadLetterWait);
                while ((long)(await failed.ExecuteScalarAsync(deadline.Token))! != ids.Count)
                    await Task.Delay(150, deadline.Token);
            }

            Assert.DoesNotContain(logs.Entries, entry => entry.Contains(ThirdPartyFailure.PersonalData, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(isolatedDb);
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
