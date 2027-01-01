using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

internal sealed class ExternalDatabasesTestModule : IApiTestModule, IPersonalReadFixture
{
    public IReadOnlyCollection<string> WholeTables => ["ExternalDatabaseConnections"];

    public IReadOnlyCollection<string> Routes =>
    [
        "GET /api/external-databases",
        "GET /api/external-databases/{id:guid}",
        "POST /api/external-databases",
        "PUT /api/external-databases/{id:guid}",
        "POST /api/external-databases/server-certificate/inspection",
        "POST /api/external-databases/{id:guid}/test",
        "DELETE /api/external-databases/{id:guid}",
    ];

    public void ConfigureSettings(IWebHostBuilder builder) => builder
        .UseSetting("Modules:ExternalDatabases:Enabled", "true")
        .UseSetting("ExternalDatabases:SecretProtection:InstallationId", "external-database-integration")
        .UseSetting("ExternalDatabases:SecretProtection:ActiveKeyId", "test")
        .UseSetting("ExternalDatabases:SecretProtection:Keys:test", ApiFactory.TestHashKey);

    public void ConfigureServices(ApiFactory factory, IServiceCollection services) { }

    public string Permission => ExternalDatabasesPermissions.Query;

    public IReadOnlyList<string> SimulateSql(IServiceCollection services, string marker, bool retry)
    {
        var sql = new QuerySession(marker, retry);
        services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester>(sql));
        services.Replace(ServiceDescriptor.Singleton<IExternalQuerySession>(sql));
        return sql.Calls;
    }

    public async Task<AssistantReadProposal> AddAsync(IServiceProvider services, string code, int port, CancellationToken ct)
    {
        var db = services.GetRequiredService<IExternalDatabaseService>();
        var saved = await db.SaveAsync(new(null, null, code, "Fixture " + code, "127.0.0.1", port, code, "reader",
            Guid.NewGuid().ToString("N"), ExternalDatabaseTlsMode.Mandatory, null, 10, true, null), ct);
        Assert.True(saved.IsSuccess, saved.IsFailure ? saved.Error.Code : null);
        var tested = (await db.TestAsync(saved.Value.Id, ct)).Value;
        Assert.Equal(ExternalDatabaseTestStatus.Succeeded, tested.LastTestStatus);
        return new(tested.Id, tested.Revision, []);
    }

    public async Task ChangeAsync(IServiceProvider services, AssistantReadProposal source, bool retest, CancellationToken ct)
    {
        var db = services.GetRequiredService<IExternalDatabaseService>();
        var id = source.ConnectionId!.Value;
        if (!retest)
        {
            Assert.True((await db.DeleteAsync(id, source.Revision!.Value, ct)).IsSuccess);
            return;
        }
        var tested = (await db.TestAsync(id, ct, source.Revision)).Value;
        Assert.Equal(ExternalDatabaseTestStatus.Succeeded, tested.LastTestStatus);
        Assert.Equal(source.Revision + 1, tested.Revision);
    }

    private sealed class QuerySession(string marker, bool retry) : IExternalDatabaseTester, IExternalQuerySession
    {
        public List<string> Calls { get; } = [];
        public Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken) =>
            Task.FromResult(Result.Success());

        public Task<Result<IReadOnlyList<string>>> SearchAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
            IReadOnlyList<string> terms, CancellationToken cancellationToken)
        {
            Calls.Add("search-" + connection.Target.DatabaseName);
            state.Discovered.Add("dbo.Items");
            return Task.FromResult(Result.Success<IReadOnlyList<string>>(["dbo.Items"]));
        }

        public Task<Result<IReadOnlyList<string>>> DescribeAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
            IReadOnlyList<string> names, CancellationToken cancellationToken)
        {
            Calls.Add("describe-" + connection.Target.DatabaseName);
            Assert.Contains("dbo.Items", state.Discovered);
            state.Described.Add("dbo.Items");
            return Task.FromResult(Result.Success<IReadOnlyList<string>>(["dbo.Items (Tag nvarchar(64))"]));
        }

        public Task<Result<ExternalQueryResult>> QueryAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
            string sql, CancellationToken cancellationToken)
        {
            Calls.Add("query-" + connection.Target.DatabaseName);
            Assert.Contains("dbo.Items", state.Described);
            if (retry && state.RetryHint is null)
            {
                state.RetryHint = "Check the column names.";
                return Task.FromResult(Result.Failure<ExternalQueryResult>(ExternalDatabaseErrors.Unavailable));
            }
            state.RetryHint = null;
            return Task.FromResult(Result.Success(new ExternalQueryResult(["Tag"], [[marker]], false)));
        }
    }
}
