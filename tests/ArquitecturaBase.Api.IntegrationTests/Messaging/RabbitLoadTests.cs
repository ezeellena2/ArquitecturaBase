using System.Diagnostics;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Emails;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Messaging;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

public sealed class RabbitLoadTests(ITestOutputHelper output)
{
    [Fact]
    public async Task A_slow_provider_keeps_no_open_transaction_and_each_committed_email_reaches_it_once_with_one_and_two_hosts()
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(4));
        var ct = timeout.Token;
        await using var factory = IdleMessagingScenario.CreateFactory();
        await using var observer = await IdleMessagingScenario.StartAsync(factory, ct);
        var database = IdleMessagingScenario.ConnectionString(factory, "api1");
        await ApiFactory.CreateSchemaAsync(database, ct);

        WebApplicationFactory<Program> Host(string role) => factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ConnectionStrings:appdb", IdleMessagingScenario.ConnectionString(factory, role))
                .UseSetting("Email:ProcessInBackground", "true")
                .ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton(TimeProvider.System)));
        });

        await using var first = Host("api1");
        await first.Services.SeedDatabaseAsync(ct);
        await ReadyAsync(first.Services, ct);
        var one = await MeasureAsync([first.Services], factory.EmailSender, observer, ct);
        await using var second = Host("api2");
        await ReadyAsync(second.Services, ct);
        var two = await MeasureAsync([first.Services, second.Services], factory.EmailSender, observer, ct);
        var json = JsonSerializer.Serialize(new[] { one, two }, JsonSerializerOptions.Web);
        output.WriteLine(json);
        var path = Environment.GetEnvironmentVariable("RABBIT_LOAD_OUTPUT");
        if (!string.IsNullOrWhiteSpace(path)) await File.WriteAllTextAsync(path, json, ct);
    }

    private static async Task ReadyAsync(IServiceProvider host, CancellationToken ct)
    {
        var listener = host.GetRequiredService<RabbitDispatch>();
        while ((await listener.CheckHealthAsync(new(), ct)).Status != HealthStatus.Healthy)
            await Task.Delay(100, ct);
    }

    private static async Task<object> MeasureAsync(IServiceProvider[] hosts, CapturingEmailSender sender,
        NpgsqlConnection observer, CancellationToken ct)
    {
        async Task EnqueueAsync(int index, string target)
        {
            await using var scope = hosts[index % hosts.Length].CreateAsyncScope();
            var queue = scope.ServiceProvider.GetRequiredService<IEmailQueue>();
            var result = await scope.ServiceProvider.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async token =>
            {
                Assert.True(await queue.TryEnqueueAsync(new EmailMessage(target, "Test", "<p>Test</p>", "Test"), token));
                return Result.Success();
            }, CommitPolicy.OnSuccess, ct);
            Assert.False(result.IsFailure);
        }

        await using var drained = new NpgsqlCommand("""
            SELECT NOT EXISTS (SELECT FROM "QueuedDeliveries")
                AND NOT EXISTS (SELECT FROM dispatch.events WHERE completed_at IS NULL OR failure IS NOT NULL OR published_at IS NULL)
                AND NOT EXISTS (SELECT FROM dispatch.quarantine)
            """, observer);
        async Task WaitForReceiptsAsync()
        {
            while (await drained.ExecuteScalarAsync(ct) is not true) await Task.Delay(25, ct);
        }

        var blocked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resume = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var slow = TestEmails.Unique("slow");
        sender.Respond = async (message, token) =>
        {
            blocked.TrySetResult();
            await resume.Task.WaitAsync(token);
            return EmailSendResult.Sent($"<{message.Id:N}@tests.example>");
        };
        try
        {
            await EnqueueAsync(0, slow);
            await blocked.Task.WaitAsync(ct);
            await using var active = new NpgsqlCommand("""
                SELECT count(*) FROM pg_stat_activity
                WHERE datname = current_database() AND usename IN ('api1', 'api2') AND state LIKE 'idle in transaction%'
                """, observer);
            Assert.Equal(0L, await active.ExecuteScalarAsync(ct));
        }
        finally
        {
            resume.TrySetResult();
            sender.Respond = null;
        }
        await WaitForReceiptsAsync();
        Assert.Equal(1, sender.CountFor(slow));

        await using var signals = new NpgsqlCommand("SELECT count(*) FROM dispatch.events WHERE queue = 'email-delivery'", observer);
        var initial = Assert.IsType<long>(await signals.ExecuteScalarAsync(ct));
        const int count = 20;
        var recipients = Enumerable.Range(0, count).Select(_ => TestEmails.Unique("load")).ToArray();
        using var process = Process.GetCurrentProcess();
        var before = await StatementDeltas.ReadAsync(observer, ct);
        var cpu = process.TotalProcessorTime;
        var elapsed = Stopwatch.StartNew();
        for (var index = 0; index < count; index++)
            await EnqueueAsync(index, recipients[index]);
        await WaitForReceiptsAsync();
        elapsed.Stop();
        var processMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
        var rows = (await StatementDeltas.ReadAsync(observer, ct)).Since(before);
        Assert.NotEmpty(rows);
        foreach (var address in recipients)
        {
            Assert.Equal(1, sender.AttemptsFor(address));
            Assert.Equal(1, sender.CountFor(address));
        }

        var published = Assert.IsType<long>(await signals.ExecuteScalarAsync(ct)) - initial;
        Assert.Equal(count, published);

        return new
        {
            signals = published, hosts = hosts.Length, sent = count, elapsedMs = elapsed.Elapsed.TotalMilliseconds, processMs,
            sqlCalls = rows.Sum(row => row.Calls), executionMs = rows.Sum(row => row.ExecutionMs),
            walBytes = rows.Sum(row => row.WalBytes), sharedReads = rows.Sum(row => row.SharedReads),
            sharedWrites = rows.Sum(row => row.SharedWrites), sharedHits = rows.Sum(row => row.SharedHits),
        };
    }
}
