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
using Wolverine;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// ADR 0040 y paso 15 de la revisión integral del 12/12 (AB-345): con la revisión real de 30 s, el aviso durable vencido de un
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
            Guid envelopeId;
            await using (var before = App(enabled: true))
            {
                await using var scope = before.Services.CreateAsyncScope();
                var services = scope.ServiceProvider;
                await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
                {
                    services.GetRequiredService<IMessageOutbox>().Schedule(
                        new HelpdeskSyncPending(Guid.CreateVersion7(), null, null), TimeProvider.System.GetUtcNow().AddHours(1));
                    return Task.FromResult(Result.Success());
                }, CommitPolicy.OnSuccess, Ct);
                envelopeId = Assert.Single(await services.GetRequiredService<ApplicationDbContext>().Database.SqlQuery<Guid>($"""
                    SELECT id AS "Value" FROM wolverine.wolverine_incoming_envelopes
                    WHERE status = 'Scheduled' AND message_type LIKE '%HelpdeskSyncPending%'
                    """).ToListAsync(Ct));
            }

            await using (var disabled = App(enabled: false, capture))
            {
                await using var scope = disabled.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

                // The notice comes due with the module off: the next pass of Wolverine finds no handler and keeps it.
                var due = TimeProvider.System.GetUtcNow().AddSeconds(-1);
                Assert.Equal(1, await db.Database.ExecuteSqlAsync($"""
                    UPDATE wolverine.wolverine_incoming_envelopes SET execution_time = {due} WHERE id = {envelopeId}
                    """, Ct));
                var kept = await UntilChangedAsync(db, envelopeId, due, TimeSpan.FromSeconds(45));

                // Then, at rest, with the real pass every 30 s: no rewrite and no log line for 70 s.
                capture.StartRecording();
                var rewrites = 0;
                var last = kept;
                var until = TimeProvider.System.GetUtcNow() + IdleWindow;
                while (TimeProvider.System.GetUtcNow() < until)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(250), Ct);
                    var current = await EnvelopeAsync(db, envelopeId);
                    if (current != last)
                    {
                        rewrites++;
                        last = current;
                    }
                }

                var lines = capture.Entries.ToArray();
                Assert.True(rewrites == 0 && lines.Length == 0,
                    $"In {IdleWindow.TotalSeconds} s the notice was rewritten {rewrites} times and the log got {lines.Length} lines: "
                    + string.Join(" | ", lines));
                Assert.Equal("Scheduled", last?.Status);
                Assert.False(await db.Database.SqlQuery<bool>($"""
                    SELECT EXISTS (SELECT 1 FROM wolverine.wolverine_dead_letters WHERE id = {envelopeId}) AS "Value"
                    """).SingleAsync(Ct));
                Assert.Equal(0, probe.Runs);
            }

            await using var resumed = App(enabled: true, fastPass: true);
            _ = resumed.Server;
            Assert.True(await probe.WaitForRunsAsync(1, TimeSpan.FromSeconds(30), Ct), "The notice did not run when the module was enabled.");
            await Task.Delay(TimeSpan.FromSeconds(3), Ct);
            Assert.Equal(1, probe.Runs);
        }
        finally
        {
            await ApiFactory.DeleteDatabaseAsync(connection);
        }

        WebApplicationFactory<Program> App(bool enabled, LogCapture? logs = null, bool fastPass = false) => factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:appdb", connection);
            builder.UseSetting("Modules:Helpdesk:Enabled", enabled ? "true" : "false");
            new HelpdeskTestModule().EnableBackgroundProcessing(builder);
            builder.UseSetting("Logging:LogLevel:Default", "Information");
            builder.UseSetting("Logging:LogLevel:Wolverine", "Information");
            builder.UseSetting("Logging:LogLevel:ArquitecturaBase", "Information");
            builder.ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton(TimeProvider.System));
                if (fastPass)
                {
                    services.ConfigureWolverine(options => options.Durability.ScheduledJobPollingTime = TimeSpan.FromSeconds(1));
                }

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

    private static async Task<EnvelopeState?> UntilChangedAsync(ApplicationDbContext db, Guid envelopeId, DateTimeOffset due, TimeSpan timeout)
    {
        var deadline = TimeProvider.System.GetUtcNow() + timeout;
        while (TimeProvider.System.GetUtcNow() < deadline)
        {
            var current = await EnvelopeAsync(db, envelopeId);
            if (current is null || current.Status != "Scheduled" || current.ExecutionTime > due)
            {
                return current;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(250), Ct);
        }

        Assert.Fail($"Wolverine did not take the due notice in {timeout.TotalSeconds} s.");
        return null;
    }

    private static async Task<EnvelopeState?> EnvelopeAsync(ApplicationDbContext db, Guid envelopeId) =>
        (await db.Database.SqlQuery<EnvelopeState>($"""
            SELECT status AS "Status", execution_time AS "ExecutionTime", attempts AS "Attempts"
            FROM wolverine.wolverine_incoming_envelopes WHERE id = {envelopeId}
            """).ToListAsync(Ct)).SingleOrDefault();

    private sealed record EnvelopeState(string Status, DateTimeOffset? ExecutionTime, int Attempts);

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
                    && (category.StartsWith("ArquitecturaBase", StringComparison.Ordinal) || category.StartsWith("Wolverine", StringComparison.Ordinal)))
                {
                    owner.Entries.Enqueue($"{logLevel} {category}: {formatter(state, exception)}");
                }
            }
        }
    }
}
