using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Jira;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Testcontainers.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

[Collection(ApiTestGroup.Name)]
public sealed class JiraClassificationOptionsCacheTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Hosts_share_successful_options_by_issue_type_and_failures_are_retried()
    {
        var prefix = $"jira-classification-tests:{Guid.CreateVersion7():N}";
        using var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);
        jira.AddComponent("Operación");
        await using var one = Host(jira, prefix);
        await using var two = Host(jira, prefix);
        jira.Down = true;
        Assert.IsType<HelpdeskClassificationOptionsResult.Unavailable>(await ReadAsync(one, HelpdeskRequestType.Problem));
        jira.Down = false;
        var listed = Assert.IsType<HelpdeskClassificationOptionsResult.Listed>(await ReadAsync(two, HelpdeskRequestType.Problem));
        var calls = jira.CallsReceived;

        var shared = Assert.IsType<HelpdeskClassificationOptionsResult.Listed>(await ReadAsync(one, HelpdeskRequestType.Problem));
        Assert.Equal(listed.Options.Components.ToArray(), shared.Options.Components.ToArray());
        Assert.Equal(calls, jira.CallsReceived);
        Assert.IsType<HelpdeskClassificationOptionsResult.Listed>(await ReadAsync(one, HelpdeskRequestType.Improvement));
        Assert.True(jira.CallsReceived > calls);
    }

    // M12: Jira is slower than the fill lease (15 s). Its owner renews the lease, so no read calls Jira again, and nothing reports
    // Redis, which answered all along.
    [Fact]
    public async Task A_slow_Jira_is_called_at_most_twice_by_five_reads_on_two_hosts_and_Redis_is_not_reported_down()
    {
        var prefix = $"jira-classification-slow:{Guid.CreateVersion7():N}";
        using var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken)
        {
            ResponseDelay = TimeSpan.FromSeconds(20),
        };
        jira.AddComponent("Operación");
        await using var one = Host(jira, prefix);
        await using var two = Host(jira, prefix);
        // Both hosts start before the reads, so the five go out together.
        Assert.NotNull(one.Services);
        Assert.NotNull(two.Services);

        var results = await Task.WhenAll(Enumerable.Range(0, 5)
            .Select(index => ReadAsync(index % 2 == 0 ? one : two, HelpdeskRequestType.Problem)));

        Assert.InRange(jira.CallsReceived, 1, 2);
        // The owner keeps its lease while Jira answers, so the other four read the same options.
        Assert.All(results, result => Assert.IsType<HelpdeskClassificationOptionsResult.Listed>(result));
        Assert.All(new[] { one, two }, host => Assert.DoesNotContain(host.Services.GetFakeLogCollector().GetSnapshot(),
            log => log.Category == typeof(JiraClassificationOptionsCache).FullName));
    }

    [Fact]
    public async Task Redis_unavailable_keeps_reading_options_from_jira()
    {
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(Ct);
        using var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);
        var component = jira.AddComponent("Operación");
        await using var host = Host(jira, "jira-classification-outage", redis.GetConnectionString());
        Assert.IsType<HelpdeskClassificationOptionsResult.Listed>(await ReadAsync(host, HelpdeskRequestType.Problem));
        var calls = jira.CallsReceived;
        await redis.StopAsync(Ct);

        var fallback = Assert.IsType<HelpdeskClassificationOptionsResult.Listed>(await ReadAsync(host, HelpdeskRequestType.Problem));
        Assert.Contains(fallback.Options.Components, item => item.Id == component);
        Assert.True(jira.CallsReceived > calls);
    }

    private WebApplicationFactory<Program> Host(SimulatedJira jira, string prefix, string? redis = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Caching:KeyPrefix", prefix);
            if (redis is not null) builder.UseSetting("ConnectionStrings:cache", redis);
            builder.ConfigureTestServices(services =>
            {
                HelpdeskTestModule.UseJira(services, jira);
                services.AddLogging(logging => logging.AddFakeLogging());
            });
        });

    private static async Task<HelpdeskClassificationOptionsResult> ReadAsync(WebApplicationFactory<Program> host, HelpdeskRequestType type)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IHelpdeskTicketClient>().ListClassificationOptionsAsync(type, Ct);
    }
}
