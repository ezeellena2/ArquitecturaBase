using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Messaging;

public sealed class IdleMessagingTests(ITestOutputHelper output)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task One_and_two_idle_hosts_perform_no_discovery_queries()
    {
        var seconds = Environment.GetEnvironmentVariable("IDLE_MESSAGING_SECONDS");
        var path = Environment.GetEnvironmentVariable("IDLE_MESSAGING_OUTPUT");
        const bool strict = true;
        var duration = int.Parse(seconds ?? "65", CultureInfo.InvariantCulture);
        Assert.InRange(duration, 65, 125);

        var windows = await IdleMessagingScenario.MeasureAsync(TimeSpan.FromSeconds(duration), Ct);
        var json = JsonSerializer.Serialize(new { strict, duration, windows }, JsonSerializerOptions.Web);
        output.WriteLine(json);
        if (!string.IsNullOrWhiteSpace(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            await File.WriteAllTextAsync(path, json, Ct);
        }

        Assert.Equal([1, 2], windows.Select(window => window.Connections.Length));
        foreach (var window in windows)
        {
            Assert.All(window.Connections, connection => Assert.True(connection.Minimum > 0));
            Assert.DoesNotContain(window.Statements, row => row.IsDiscovery || row.Kind == StatementKind.Other);
        }
    }

    [Fact]
    public async Task Empty_lookups_are_counted_once_per_call_across_reconnects_but_a_listener_does_not_poll()
    {
        await using var factory = IdleMessagingScenario.CreateFactory();
        await using var observer = await IdleMessagingScenario.StartAsync(factory, Ct);
        await using var api = new NpgsqlConnection(IdleMessagingScenario.ConnectionString(factory, "api1", pooling: false));
        await api.OpenAsync(Ct);
        const string lookup = "SELECT id FROM dispatch.events WHERE published_at IS NULL ORDER BY id";
        await using var setup = new NpgsqlCommand("""
            CREATE SCHEMA hangfire;
            CREATE TABLE hangfire.job (id integer);
            CREATE SCHEMA dispatch;
            CREATE TABLE dispatch.events (id integer, published_at timestamptz);
            LISTEN idle_control
            """, api);
        await setup.ExecuteNonQueryAsync(Ct);
        await using var poll = new NpgsqlCommand(lookup, api);
        await poll.ExecuteNonQueryAsync(Ct);
        var before = await StatementDeltas.ReadAsync(observer, Ct);
        var waiting = api.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        await using var wake = new NpgsqlCommand("NOTIFY idle_control", observer);
        await wake.ExecuteNonQueryAsync(Ct);
        Assert.True(await waiting);
        var quiet = await StatementDeltas.ReadAsync(observer, Ct);
        Assert.Empty(quiet.Since(before));

        await api.CloseAsync();
        await api.OpenAsync(Ct);
        await poll.ExecuteNonQueryAsync(Ct);
        await using var job = new NpgsqlCommand("INSERT INTO hangfire.job (id) VALUES (1)", api);
        await job.ExecuteNonQueryAsync(Ct);
        var after = await StatementDeltas.ReadAsync(observer, Ct);
        var changes = after.Since(quiet);
        var delta = Assert.Single(changes, item => item.IsDiscovery);
        Assert.Equal("api1", delta.Role);
        Assert.Equal(StatementKind.Dispatch, delta.Kind);
        Assert.Equal(1, delta.Calls);
        Assert.Equal(0, delta.Rows);
        var created = Assert.Single(changes, item => item.Kind == StatementKind.JobCreated);
        Assert.Equal(1, created.Rows);
        Assert.True(created.WalBytes > 0);
        Assert.Throws<InvalidOperationException>(() => quiet.Since(after));

        await using var dispatch = new NpgsqlCommand("SELECT id FROM dispatch.events WHERE published_at IS NULL", api);
        await dispatch.ExecuteNonQueryAsync(Ct);
        var latest = await StatementDeltas.ReadAsync(observer, Ct);
        var pending = Assert.Single(latest.Since(after), item => item.IsDiscovery);
        Assert.Equal(StatementKind.Dispatch, pending.Kind);
        Assert.Equal(0, pending.Rows);
    }

    [Theory]
    [InlineData("SELECT count(*) FROM dispatch.events WHERE published_at IS NULL", "Dispatch")]
    [InlineData("SELECT id FROM dispatch.events WHERE completed_at IS NULL", "Dispatch")]
    [InlineData("SELECT min(due_at) FROM dispatch.events WHERE completed_at IS NULL", "Dispatch")]
    [InlineData("SELECT COUNT(*) FROM dispatch.quarantine", "Other")]
    [InlineData("select pg_try_advisory_xact_lock($1)", "Coordination")]
    [InlineData("select * from hangfire.lock", "Coordination")]
    [InlineData("SELECT id, queue, due_at FROM dispatch.events WHERE origin = $1 AND published_at IS NULL ORDER BY sequence LIMIT $2", "Dispatch")]
    [InlineData("SELECT id FROM dispatch.events WHERE id = $1", "Other")]
    [InlineData("DISCARD ALL", "Session")]
    [InlineData("SELECT 1 FROM \"PendingWork\" WHERE available = $1", "Other")]
    [InlineData("select value from \"hangfire\".\"set\" where score between $1 and $2", "Agenda")]
    [InlineData("UPDATE \"hangfire\".jobqueue SET fetchedat = now() WHERE id IN (SELECT id FROM \"hangfire\".jobqueue FOR UPDATE SKIP LOCKED)", "Dequeue")]
    [InlineData("DELETE FROM hangfire.job WHERE expireat < $1", "Maintenance")]
    [InlineData("UPDATE hangfire.server SET lastheartbeat = now()", "Maintenance")]
    [InlineData("BEGIN ISOLATION LEVEL READ COMMITTED", "Transaction")]
    [InlineData("INSERT INTO hangfire.job (id) VALUES ($1)", "JobCreated")]
    [InlineData("SELECT id FROM hangfire.job WHERE id = $1", "Other")]
    public void Discovery_is_distinct_from_transactions_cleanup_heartbeat_and_job_execution(string sql, string expected)
        => Assert.Equal(expected, StatementDeltas.Classify(sql).ToString());
}
