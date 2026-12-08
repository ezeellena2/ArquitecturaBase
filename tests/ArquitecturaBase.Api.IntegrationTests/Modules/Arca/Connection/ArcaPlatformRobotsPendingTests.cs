using System.Threading.Channels;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Services.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.Users;
using ArquitecturaBase.Infrastructure.Modules.Arca.Connection.Robot;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Connection;

/// <summary>
/// ADR 0026, ADR 0039 (MW5, AB-298): programar o despertar el lado de la plataforma del robot de ARCA publica
/// <see cref="ArcaPlatformRobotsPending"/> en su unidad de trabajo; un rollback no avisa; un plazo futuro queda programado en Wolverine; y
/// <see cref="ArcaCompanyRobotBackgroundService"/> (#18) sigue leyendo su cola en memoria sin tablas de Wolverine ni de Hangfire.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ArcaPlatformRobotsPendingTests(ApiFactory factory)
{
    private static readonly TimeSpan Promptly = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Silence = TimeSpan.FromMilliseconds(800);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Platform_notice_wakes_the_wolverine_handler_on_commit_ignores_rollback_and_schedules_future_delays()
    {
        var probe = new PlatformRoundProbe(TimeSpan.Zero, TimeSpan.FromMinutes(3));
        var connection = factory.NewDatabaseConnectionString("arca_robot_mw5");
        await ApiFactory.CreateSchemaAsync(connection, Ct);

        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", connection)
            .UseSetting("Arca:Robot:Enabled", "true")
            .UseSetting("Arca:Robot:ProcessInBackground", "true")
            .ConfigureTestServices(services =>
            {
                services.RemoveAll<IArcaPlatformRobotRoundService>();
                services.AddScoped<IArcaPlatformRobotRoundService>(_ => probe);
            }));
        await host.Services.SeedDatabaseAsync(Ct);

        await using (var scope = host.Services.CreateAsyncScope())
        {
            var rolledBack = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                scope.ServiceProvider.GetRequiredService<IArcaRobotRunRepository>().AddPlatformNotice();
                return Task.FromResult(Result.Failure(UserErrors.NotFound));
            }, CommitPolicy.OnSuccess, Ct);
            Assert.True(rolledBack.IsFailure);
        }

        Assert.False(await probe.WaitForRoundsAsync(1, Silence, Ct));

        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(_ =>
            {
                scope.ServiceProvider.GetRequiredService<IArcaRobotRunRepository>().AddPlatformNotice();
                return Task.FromResult(Result.Success());
            }, CommitPolicy.OnSuccess, Ct);
        }

        Assert.True(await probe.WaitForRoundsAsync(2, Promptly, Ct));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Promptly);
        while (await ScheduledCountAsync(connection) == 0)
        {
            await Task.Delay(40, timeout.Token);
        }
    }

    [Fact]
    public async Task Company_robot_background_service_runs_in_memory_without_wolverine_or_hangfire_tables()
    {
        var completed = Channel.CreateUnbounded<Guid>();
        var browserOptions = Options.Create(new ArcaRobotBrowserOptions
        {
            Enabled = true,
            ProcessInBackground = true,
            QueueCapacity = 2,
            Platform = new ArcaRobotPlatformCredentials { LoginCuit = "30-71999888-3", FiscalKey = "clave-plataforma" },
        });
        var queue = new ArcaCompanyRobotQueue(browserOptions);
        var robot = new InMemoryDelegationRobot();
        var services = new ServiceCollection();
        services.AddScoped<IArcaRobotRunStore>(_ => new CapturingRobotRunStore(completed.Writer));
        await using var provider = services.BuildServiceProvider();

        var processor = new ArcaRobotProcessor(
            provider.GetRequiredService<IServiceScopeFactory>(),
            robot,
            TimeProvider.System,
            NullLogger<ArcaRobotProcessor>.Instance);

        using var worker = new ArcaCompanyRobotBackgroundService(
            queue,
            processor,
            browserOptions,
            NullLogger<ArcaCompanyRobotBackgroundService>.Instance);

        await worker.StartAsync(Ct);
        try
        {
            var runId = Guid.CreateVersion7();
            var job = new ArcaCompanyRobotWorkResponse(
                runId,
                Guid.CreateVersion7(),
                "20000000060",
                "30719998883",
                ["wsfe"],
                ["wsfe"],
                new Dictionary<string, string>(StringComparer.Ordinal));
            var credentials = new ArcaFiscalCredentials("20000000060", new ArcaFiscalKey("clave-cliente-memoria"));

            Assert.True(queue.TryEnqueue(job, credentials));

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            timeout.CancelAfter(Promptly);
            Assert.Equal(runId, await completed.Reader.ReadAsync(timeout.Token));
            Assert.True(credentials.Key.IsEmpty);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private static async Task<long> ScheduledCountAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(
            "SELECT COUNT(*) FROM wolverine.wolverine_incoming_envelopes WHERE status = 'Scheduled'",
            connection);
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private sealed class PlatformRoundProbe(params TimeSpan?[] script) : IArcaPlatformRobotRoundService
    {
        private readonly Queue<TimeSpan?> replies = new(script);
        private readonly Channel<int> rounds = Channel.CreateUnbounded<int>();
        private int count;

        public Task<TimeSpan?> RunAsync(CancellationToken cancellationToken)
        {
            rounds.Writer.TryWrite(Interlocked.Increment(ref count));
            lock (replies)
            {
                return Task.FromResult(replies.Count > 0 ? replies.Dequeue() : null);
            }
        }

        public async Task<bool> WaitForRoundsAsync(int expected, TimeSpan timeout, CancellationToken cancellationToken)
        {
            if (Volatile.Read(ref count) >= expected) return true;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            cts.CancelAfter(timeout);
            try
            {
                while (await rounds.Reader.ReadAsync(cts.Token) < expected)
                {
                }

                return true;
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return Volatile.Read(ref count) >= expected;
            }
        }
    }

    private sealed class InMemoryDelegationRobot : IArcaDelegationRobot
    {
        public Task<ArcaRobotOutcome> RunCompanyAsync(
            ArcaCompanyRobotWorkResponse job,
            ArcaFiscalCredentials credentials,
            IArcaRobotProgress progress,
            CancellationToken cancellationToken)
        {
            _ = (job, progress, cancellationToken);
            _ = credentials.Key.Reveal();
            return Task.FromResult(ArcaRobotOutcome.Success);
        }

        public Task<ArcaRobotOutcome> RunPlatformAsync(
            ArcaPlatformRobotWorkResponse job,
            IArcaRobotProgress progress,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class CapturingRobotRunStore(ChannelWriter<Guid> completed) : IArcaRobotRunStore
    {
        public Task<bool> RenewLeaseAsync(Guid runId, Guid owner, CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<bool> FinishCompanyAsync(Guid runId, Guid owner, ArcaRobotOutcome outcome, CancellationToken cancellationToken)
        {
            completed.TryWrite(runId);
            return Task.FromResult(true);
        }

        public Task<Result<ArcaCompanyRobotWorkResponse>> ReserveCompanyAsync(Guid operatorId, Guid owner, long expectedRevision, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<bool> BeginStepAsync(Guid runId, Guid owner, string step, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> RecordStepOutputAsync(Guid runId, Guid owner, string step, string output, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> CompleteStepAsync(Guid runId, Guid owner, string step, string? output, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Result> CompleteCompanyByHandAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<Result> RearmPlatformAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ArcaPlatformRobotWorkResponse?> ReservePlatformAsync(Guid runId, Guid owner, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> InstallPlatformCertificateAsync(Guid runId, Guid owner, string certificatePem, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> FinishPlatformAsync(Guid runId, Guid owner, ArcaRobotOutcome outcome, Result<ArcaTestResponse>? verification, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
