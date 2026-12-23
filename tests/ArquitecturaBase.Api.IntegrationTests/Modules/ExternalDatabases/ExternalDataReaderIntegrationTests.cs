using System.Data;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.ExternalData;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.ExternalData;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

/// <summary>
/// The read of a module through the application (AB-442): it only knows the code of a connection, that an administrator saves, tests and
/// pauses in its screen. The SQL Server is replaced here; the real one is in <see cref="ExternalDatabaseSqlServerTests"/>.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ExternalDataReaderIntegrationTests(ApiFactory factory)
{
    private static readonly ExternalDataQuery Docks = new("docks.list", "SELECT Code FROM dbo.Docks", 10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_module_reads_by_code_the_connection_that_an_administrator_left_ready()
    {
        var database = factory.NewDatabaseConnectionString("external_read");
        await ApiFactory.CreateSchemaAsync(database, Ct);
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:appdb", database)
            .ConfigureTestServices(services =>
            {
                services.Replace(ServiceDescriptor.Singleton<IExternalDatabaseTester>(new ReadOnlyAccount()));
                services.Replace(ServiceDescriptor.Singleton<IExternalDataSession>(new OneDock()));
            }));
        await host.Services.SeedDatabaseAsync(Ct);
        using var client = host.CreateClient();
        var admin = await AdminUsersApi.SignInAsync(factory, client);
        Dictionary<string, object?> connection = new()
        {
            ["code"] = "erp", ["name"] = "ERP", ["password"] = "fictional", ["host"] = "127.0.0.1", ["port"] = 14330, ["databaseName"] = "erp",
            ["sqlUserName"] = "reader", ["tlsMode"] = "Mandatory", ["isEnabled"] = true,
        };
        using var created = await admin.SendAsync(HttpMethod.Post, "/api/external-databases", connection);
        created.EnsureSuccessStatusCode();
        var id = (await created.ReadJsonAsync()).GetProperty("id").GetGuid();

        Assert.Equal(ExternalDataErrors.NotReady, (await ReadAsync(host.Services, "erp")).Error);
        using var tested = await admin.SendAsync(HttpMethod.Post, $"/api/external-databases/{id}/test");
        tested.EnsureSuccessStatusCode();
        Assert.Equal(["D-1"], (await ReadAsync(host.Services, "erp")).Value);
        Assert.Equal(ExternalDataErrors.NotReady, (await ReadAsync(host.Services, "other")).Error);

        connection["isEnabled"] = false;
        connection["password"] = null;
        connection["expectedRevision"] = (await tested.ReadJsonAsync()).GetProperty("revision").GetInt64();
        using var paused = await admin.SendAsync(HttpMethod.Put, $"/api/external-databases/{id}", connection);
        paused.EnsureSuccessStatusCode();
        Assert.Equal(ExternalDataErrors.NotReady, (await ReadAsync(host.Services, "erp")).Error);
    }

    [Fact]
    public async Task With_the_module_off_the_read_answers_that_nothing_is_ready()
    {
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("Modules:ExternalDatabases:Enabled", "false"));

        Assert.Equal(ExternalDataErrors.NotReady, (await ReadAsync(host.Services, "erp")).Error);
    }

    private static async Task<Result<IReadOnlyList<string>>> ReadAsync(IServiceProvider services, string connection)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IExternalDataReader>().ListAsync(connection, Docks, record => record.GetString(0), Ct);
    }

    private sealed class ReadOnlyAccount : IExternalDatabaseTester
    {
        public Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken) => Task.FromResult(Result.Success());
    }

    private sealed class OneDock : IExternalDataSession
    {
        public Task<Result<IReadOnlyList<T>>> ListAsync<T>(ExternalDatabaseTestRow connection, ExternalDataQuery query, Func<IDataRecord, T> map,
            CancellationToken cancellationToken)
        {
            using var table = new DataTable();
            table.Columns.Add("Code", typeof(string));
            table.Rows.Add("D-1");
            using var record = table.CreateDataReader();
            record.Read();
            return Task.FromResult<Result<IReadOnlyList<T>>>(new List<T> { map(record) });
        }
    }
}
