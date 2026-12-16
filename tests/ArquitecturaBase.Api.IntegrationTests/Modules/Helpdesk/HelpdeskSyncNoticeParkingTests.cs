using System.Collections.Concurrent;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// ADR 0050 (AB-345): el aviso durable vencido de un
/// módulo apagado queda en su cola sin costo en reposo (ninguna reescritura ni línea de log en 70 s) y, al prender el módulo,
/// su handler corre una sola vez. Se prueba con el aviso de la consulta a Jira; WhatsApp tiene su propia prueba.
/// </summary>
[Collection(AloneTestGroup.Name)]
public sealed class HelpdeskSyncNoticeParkingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly TimeSpan IdleWindow = TimeSpan.FromSeconds(70);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_due_notice_of_a_disabled_module_waits_without_rewrites_or_log_lines_and_runs_once_when_enabled()
    {
        var connection = factory.NewDatabaseConnectionString("p15_parking");
        await ApiFactory.CreateSchemaAsync(connection, Ct);
        var probe = new RoundProbe();
        var capture = new LogCapture();
        try
        {
            Guid eventId;
            await using (var before = App(enabled: true))
            {
                await using var scope = before.Services.CreateAsyncScope();
                var services = scope.ServiceProvider;
                await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
                {
                    services.GetRequiredService<IMessageOutbox>().Schedule(
                        new HelpdeskSyncPending(Guid.CreateVersion7(), null, null), TimeProvider.System.GetUtcNow().AddSeconds(4));
                    return Task.FromResult(Result.Success());
                }, CommitPolicy.OnSuccess, Ct);
                eventId = Assert.Single(await services.GetRequiredService<ApplicationDbContext>().Database.SqlQueryRaw<Guid>("""
                    SELECT id AS "Value" FROM dispatch.events
                    WHERE queue = 'helpdesk-sync' AND completed_at IS NULL AND due_at > statement_timestamp()
                    """).ToListAsync(Ct));
            }

            await using (var disabled = App(enabled: false, capture))
            {
                await using var scope = disabled.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

                // Esperar a que el broker confirme el aviso y pase su vencimiento sin consumidor.
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(45));
                while (!await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (SELECT FROM dispatch.events WHERE id = {eventId}
                        AND published_at IS NOT NULL AND due_at <= statement_timestamp()) AS "Value"
                    """).SingleAsync(timeout.Token))
                {
                    await Task.Delay(100, timeout.Token);
                }

                // xmin cambia ante cualquier UPDATE, aunque vuelva a dejar los mismos valores.
                var version = await PendingVersionAsync(db, eventId);
                capture.StartRecording();
                await Task.Delay(IdleWindow, Ct);
                Assert.Equal(version, await PendingVersionAsync(db, eventId));
                Assert.Empty(capture.Entries);
                Assert.False(await db.Database.SqlQueryRaw<bool>("""
                    SELECT EXISTS (SELECT FROM dispatch.quarantine WHERE queue = 'helpdesk-sync') AS "Value"
                    """).SingleAsync(Ct));
                Assert.Equal(0, probe.Runs);
            }

            await using var resumed = App(enabled: true);
            _ = resumed.Server;
            Assert.True(await probe.WaitForRunsAsync(1, TimeSpan.FromSeconds(30), Ct), "The notice did not run when the module was enabled.");
            await Task.Delay(TimeSpan.FromSeconds(3), Ct);
            Assert.Equal(1, probe.Runs);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(connection);
        }

        WebApplicationFactory<Program> App(bool enabled, LogCapture? logs = null) => factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:appdb", connection);
            builder.UseSetting("Modules:Helpdesk:Enabled", enabled ? "true" : "false");
            new HelpdeskTestModule().EnableBackgroundProcessing(builder);
            builder.UseSetting("Logging:LogLevel:Default", "Information");
            builder.UseSetting("Logging:LogLevel:RabbitMQ", "Information");
            builder.UseSetting("Logging:LogLevel:ArquitecturaBase", "Information");
            builder.ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton(TimeProvider.System));

                if (logs is not null)
                {
                    services.AddSingleton<ILoggerProvider>(logs);
                }

                if (enabled)
                {
                    services.Replace(ServiceDescriptor.Singleton<IHelpdeskSyncRoundService>(probe));
                }
            });
        });
    }

    private static Task<string> PendingVersionAsync(ApplicationDbContext db, Guid eventId) =>
        db.Database.SqlQuery<string>($"""
            SELECT xmin::text AS "Value" FROM dispatch.events
            WHERE id = {eventId} AND completed_at IS NULL AND failure IS NULL AND owner_id IS NULL AND attempt = 0
            """).SingleAsync(Ct);

    private sealed class RoundProbe : IHelpdeskSyncRoundService
    {
        private int _runs;

        public int Runs => Volatile.Read(ref _runs);

        public Task RunAsync(HelpdeskSyncPending message, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _runs);
            return Task.CompletedTask;
        }

        public async Task<bool> WaitForRunsAsync(int count, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var deadline = TimeProvider.System.GetUtcNow() + timeout;
            while (Runs < count && TimeProvider.System.GetUtcNow() < deadline)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
            }

            return Runs >= count;
        }
    }

    private sealed class LogCapture : ILoggerProvider
    {
        private volatile bool _recording;

        public ConcurrentQueue<string> Entries { get; } = new();

        public void StartRecording() => _recording = true;

        public ILogger CreateLogger(string categoryName) => new CategoryLogger(this, categoryName);

        public void Dispose()
        {
        }

        private sealed class CategoryLogger(LogCapture owner, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (owner._recording && logLevel >= LogLevel.Information
                    && (category.StartsWith("ArquitecturaBase", StringComparison.Ordinal) || category.StartsWith("RabbitMQ", StringComparison.Ordinal)))
                {
                    owner.Entries.Enqueue($"{logLevel} {category}: {formatter(state, exception)}");
                }
            }
        }
    }
}
