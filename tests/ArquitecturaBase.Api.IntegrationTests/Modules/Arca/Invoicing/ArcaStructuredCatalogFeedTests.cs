using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Arca;
using ArquitecturaBase.Application.Interfaces.Channels;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Invoicing;

/// <summary>
/// ARCA como origen de los catálogos de formularios, con PostgreSQL y <c>FakeArca</c>, por el puerto neutral: sin conexión
/// devuelve por qué; con conexión, cada tabla vigente con su código y, en las alícuotas, Exento y No gravado.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ArcaStructuredCatalogFeedTests(ApiFactory factory) : IDisposable
{
    private readonly FakeArcaCertificateAuthority authority = new();

    [Fact]
    public async Task Catalog_hosts_share_successful_parameters_and_failures_are_retried()
    {
        const string table = "arca.concepts";
        const string operation = "FEParamGetTiposConcepto";
        var ct = TestContext.Current.CancellationToken;
        var prefix = $"arca-catalog-tests:{Guid.CreateVersion7():N}";
        await using var first = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        await using var second = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:KeyPrefix", prefix));
        await ArcaVoucherScenario.ConnectAsync(factory, authority);
        try
        {
            var arca = first.Services.GetRequiredService<FakeArca>();
            Assert.NotNull((await ReadFromAsync(first, "arca.currencies", ct)).Items);
            arca.Fail(Wsfe.Value, FakeArcaFailure.ServiceUnavailable);
            Assert.Null((await ReadFromAsync(first, table, ct)).Items);
            Assert.NotNull((await ReadFromAsync(first, table, ct)).Items);
            Assert.Equal(2, arca.Calls(operation, Wsfe.Value));

            Assert.NotNull((await ReadFromAsync(second, table, ct)).Items);
            Assert.Equal(0, second.Services.GetRequiredService<FakeArca>().Calls(operation, Wsfe.Value));
        }
        finally
        {
            await ArcaVoucherScenario.RemoveAsync(factory);
        }
    }

    [Fact]
    public async Task Catalog_parameters_fall_back_to_arca_when_redis_is_down()
    {
        const string table = "arca.concepts";
        const string operation = "FEParamGetTiposConcepto";
        var ct = TestContext.Current.CancellationToken;
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(ct);
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:cache", redis.GetConnectionString()));
        await ArcaVoucherScenario.ConnectAsync(factory, authority);
        try
        {
            Assert.NotNull((await ReadFromAsync(host, table, ct)).Items);
            await redis.StopAsync(ct);
            Assert.NotNull((await ReadFromAsync(host, table, ct)).Items);
            Assert.Equal(2, host.Services.GetRequiredService<FakeArca>().Calls(operation, Wsfe.Value));
        }
        finally
        {
            await ArcaVoucherScenario.RemoveAsync(factory);
        }
    }

    private static async Task<StructuredFeedReadResponse> ReadFromAsync(WebApplicationFactory<Program> host, string key, CancellationToken ct)
    {
        await using var scope = host.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetServices<IStructuredCatalogFeed>()
            .Single(feed => feed.Catalogs.Any(catalog => catalog.Key == key)).ReadAsync(key, ct);
    }

    [Fact]
    public async Task Without_a_connection_the_feed_says_why_and_with_one_it_reads_each_table()
    {
        var ct = TestContext.Current.CancellationToken;
        factory.Services.GetRequiredService<FakeArca>().Reset();

        Assert.Equal("Arca.Connection.NotConnected", (await ReadAsync("arca.concepts")).FailureCode);
        Assert.Equal("Arca.Invoicing.CatalogUnknown", (await ReadAsync("arca.unknown", feedOf: "arca.concepts")).FailureCode);

        await ArcaVoucherScenario.ConnectAsync(factory, authority);
        try
        {
            var concepts = await ReadAsync("arca.concepts");
            Assert.Equal([("1", "1"), ("2", "2"), ("3", "3")], concepts.Items!.Select(item => (item.Code, item.Value!)));
            var rates = await ReadAsync("arca.vat-rates");
            Assert.Equal(["exempt", "not-taxed"], rates.Items!.TakeLast(2).Select(item => item.Code));
            var conditions = await ReadAsync("arca.vat-conditions");
            Assert.Equal(conditions.Items!.Count, conditions.Items.DistinctBy(item => item.Code).Count());
            Assert.Null((await ReadAsync("arca.currencies")).Items![0].Value);
        }
        finally
        {
            await ArcaVoucherScenario.RemoveAsync(factory);
        }

        // The feed that declares the key, or the one that declares feedOf when the key is one it does not keep.
        async Task<Application.Models.StructuredData.StructuredFeedReadResponse> ReadAsync(string key, string? feedOf = null)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetServices<IStructuredCatalogFeed>()
                .Single(feed => feed.Catalogs.Any(catalog => catalog.Key == (feedOf ?? key))).ReadAsync(key, ct);
        }
    }

    // H4: without Facturación chosen, or with the connection asking for attention (a service added waits for a passing test), the
    // feed answers why without asking ARCA for a ticket that would not serve.
    [Fact]
    public async Task Without_invoicing_chosen_or_an_active_connection_the_feed_does_not_ask_for_a_ticket()
    {
        var ct = TestContext.Current.CancellationToken;
        var arca = factory.Services.GetRequiredService<FakeArca>();
        arca.Reset();
        await ArcaVoucherScenario.ConnectAsync(factory, authority);
        try
        {
            await ChooseAsync([]);
            Assert.Equal("Arca.Connection.ServiceNotChosen", (await ReadAsync("arca.concepts")).FailureCode);
            await ChooseAsync([Wsfe]);
            Assert.Equal("Arca.Connection.NotActive", (await ReadAsync("arca.concepts")).FailureCode);
            Assert.Equal(0, arca.Calls("loginCms", Wsfe.Value));
        }
        finally
        {
            await ArcaVoucherScenario.RemoveAsync(factory);
        }

        Task ChooseAsync(ArcaServiceCode[] chosen) => factory.InTransactionAsync(async services =>
        {
            var connection = (await services.GetRequiredService<IArcaConnectionRepository>().GetConnectionAsync(ct))!;
            Assert.True(connection.ChooseServices(chosen, [Wsfe, Registry], [Registry]).IsSuccess);
        });

        async Task<StructuredFeedReadResponse> ReadAsync(string key)
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetServices<IStructuredCatalogFeed>().Single(feed => feed.Catalogs.Any(catalog => catalog.Key == key)).ReadAsync(key, ct);
        }
    }

    private static readonly ArcaServiceCode Wsfe = ArcaServiceCode.Create("wsfe")!.Value;
    private static readonly ArcaServiceCode Registry = ArcaServiceCode.Create("ws_sr_constancia_inscripcion")!.Value;

    public void Dispose() => authority.Dispose();
}
