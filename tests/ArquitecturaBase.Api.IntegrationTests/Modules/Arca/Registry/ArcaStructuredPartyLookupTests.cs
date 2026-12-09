using System.Globalization;
using System.Security.Claims;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Arca;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Domain.Modules.Arca.Connection;
using ArquitecturaBase.Infrastructure.Modules.Arca.Registry;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;
using Testcontainers.Redis;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Registry;

/// <summary>
/// «Completar con ARCA» por el puerto neutral, con PostgreSQL y <c>FakeArca</c>: una CUIT inválida no llega a ARCA; sin conexión
/// dice por qué; con conexión, la constancia trae el nombre (también entero en «Razón social»), la condición frente al IVA del
/// receptor y el domicilio, y una CUIT que
/// el padrón no tiene responde que no la encontró. En delegación la consulta la plataforma con su CUIT, sin que la empresa delegue
/// la constancia. Una CUIT que ya respondió sale de la caché y una falla se vuelve a consultar; cada persona tiene un cupo de CUIT
/// distintas por minuto, y repetir una no lo gasta.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ArcaStructuredPartyLookupTests(ApiFactory factory) : IDisposable
{
    private readonly FakeArcaCertificateAuthority authority = new();

    [Fact]
    public async Task The_registry_completes_a_customer_from_its_cuit()
    {
        var arca = factory.Services.GetRequiredService<FakeArca>();
        arca.Reset();

        Assert.Equal("Arca.Registry.CuitInvalid", (await FindAsync("30500010913")).FailureCode);
        Assert.Equal("Arca.Connection.NotConnected", (await FindAsync("30500010912")).FailureCode);

        await ArcaVoucherScenario.ConnectAsync(factory, authority);
        try
        {
            // The whole legal name also goes in its own field: the text of an option of «Clientes» admits 30 characters.
            const string legalName = "Cooperativa Eléctrica Popular y de Consumo Limitada del Sur de Córdoba";
            arca.Person = new FakeArcaPerson(legalName, null, null, "Ruta 9 km 400", "Marcos Juárez", "CORDOBA", [30], false, []);
            var found = await FindAsync("30-50001091-2");
            Assert.Equal(legalName, found.Name);
            // B5: with the initial «Cliente» chooses first by.
            Assert.Equal(("30500010912", legalName, "1", "C"), (found.Fields!["tax_id"], found.Fields["legal_name"], found.Fields["vat_condition"], found.Fields["initial"]));
            Assert.Contains("Ruta 9 km 400", found.Fields["address"], StringComparison.Ordinal);

            arca.Person = null;
            Assert.Equal("Arca.Registry.PersonNotFound", (await FindAsync("20123456786")).FailureCode);

            // B3: with errors in what decides the VAT condition it is not inferred (it would be a B instead of an A), and asks to check.
            arca.Person = new FakeArcaPerson("Comercial del Sur S.A.", null, null, "Ruta 8 km 225", "Pergamino", "BUENOS AIRES", [], false, [],
                ["No cumple con las condiciones para enviar datos del regimen general"]);
            Assert.Equal("Arca.Registry.VatConditionUnclear", (await FindAsync("30712345671")).FailureCode);

            // H14: only the fault of a CUIT that does not exist says so; another one is ARCA refusing the request.
            arca.PersonFault = "Error interno de la aplicacion";
            Assert.Equal("Arca.Connection.ServiceRejected", (await FindAsync("20111111112")).FailureCode);
            arca.PersonFault = null;
        }
        finally
        {
            arca.Person = FakeArca.Company;
            await ArcaVoucherScenario.RemoveAsync(factory);
        }
    }

    [Fact]
    public async Task In_delegation_the_platform_completes_a_customer_with_its_own_cuit()
    {
        await using var scenario = await ArcaHttpScenario.CreateAsync(factory, authority);
        // La empresa todavía no delegó Facturación: el ticket sólo representa a la plataforma, y a la constancia le alcanza.
        scenario.Arca.Relations = [ArcaPersistenceScenario.PlatformCuit];
        await scenario.StartAsync([FakeArca.InvoicingService], mode: "PlatformDelegation");
        await scenario.UploadAsync();
        scenario.Arca.Person = new FakeArcaPerson("Comercial del Sur SA", null, null, "Ruta 9 km 400", "Marcos Juárez", "CORDOBA", [30], false, []);

        var found = await FindAsync("30-50001091-2");

        Assert.Equal(("Comercial del Sur SA", null), (found.Name, found.FailureCode));
        var consulted = scenario.Arca.LastRequest("getPersona_v2")!;
        Assert.Equal((ArcaPersistenceScenario.PlatformCuit, "30500010912"), (consulted.Element("cuitRepresentada")?.Value, consulted.Element("idPersona")?.Value));
    }

    [Fact]
    public async Task A_cuit_that_answered_comes_from_the_cache_and_a_failure_is_asked_again()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = factory.WithWebHostBuilder(builder =>
            builder.UseSetting("Caching:KeyPrefix", $"arca-registry-hit:{Guid.CreateVersion7():N}"));
        var arca = host.Services.GetRequiredService<FakeArca>();
        var certificate = await ArcaVoucherScenario.ConnectAsync(factory, authority);
        try
        {
            // Another CUIT first, so the ticket of the constancia is ready and the failure falls on the registry.
            arca.Person = new FakeArcaPerson("Comercial del Sur SA", null, null, "Ruta 9 km 400", "Marcos Juárez", "CORDOBA", [30], false, []);
            Assert.Null((await LookupAsync("20-12345678-6")).FailureCode);
            arca.Fail(FakeArca.RegistryService, FakeArcaFailure.ServiceUnavailable);
            Assert.Equal("Arca.Connection.Unavailable", (await LookupAsync("30-50001091-2")).FailureCode);

            Assert.Equal("Comercial del Sur SA", (await LookupAsync("30500010912")).Name);
            var calls = arca.Calls("getPersona_v2", FakeArca.RegistryService);
            var tickets = arca.Calls("loginCms", FakeArca.RegistryService);
            arca.Person = new FakeArcaPerson("Otra razón social SA", null, null, null, null, null, [30], false, []);

            using (var sql = factory.CaptureSqlCommands())
            {
                Assert.Equal("Comercial del Sur SA", (await LookupAsync("30-50001091-2")).Name);
                var command = Assert.Single(sql.Commands).CommandText;
                Assert.DoesNotContain("pg_advisory_xact_lock", command, StringComparison.Ordinal);
                Assert.DoesNotContain("\"ArcaAccessTickets\"", command, StringComparison.Ordinal);
                Assert.DoesNotContain("\"ProtectedPrivateKey\"", command, StringComparison.Ordinal);
            }

            await factory.ExecuteDbContextAsync(async db =>
            {
                var active = await db.Set<ArcaCertificate>().SingleAsync(row => row.Id == certificate.Id, ct);
                active.Load(active.CertificatePem!, active.NotBeforeUtc!.Value, factory.Clock.GetUtcNow().UtcDateTime.AddSeconds(-1), active.Thumbprint!);
                await db.SaveChangesAsync(ct);
            });
            Assert.Equal("Arca.Connection.CertificateExpired", (await LookupAsync("30500010912")).FailureCode);
            Assert.Equal(calls, arca.Calls("getPersona_v2", FakeArca.RegistryService));
            Assert.Equal(tickets, arca.Calls("loginCms", FakeArca.RegistryService));
        }
        finally
        {
            await ArcaVoucherScenario.RemoveAsync(factory);
        }

        Task<StructuredPartyLookupResponse> LookupAsync(string cuit) => FindInAsync(host.Services, cuit, ct);
    }

    [Theory]
    [InlineData("stopped")]
    [InlineData("paused")]
    [InlineData("out of memory")]
    public async Task A_redis_outage_uses_the_registry_once_per_lookup_and_warns_once(string outage)
    {
        var ct = TestContext.Current.CancellationToken;
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(ct);
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:cache", redis.GetConnectionString())
            .UseSetting("Caching:KeyPrefix", $"arca-registry-down:{Guid.CreateVersion7():N}")
            .ConfigureTestServices(services => services.AddLogging(logging => logging.AddFakeLogging())));
        var arca = host.Services.GetRequiredService<FakeArca>();
        arca.Person = FakeArca.Company with { BusinessName = "Padrón directo SA" };
        await ArcaVoucherScenario.ConnectAsync(factory, authority);
        var paused = false;
        try
        {
            Assert.Null((await FindInAsync(host.Services, "20123456786", ct)).FailureCode);
            switch (outage)
            {
                case "stopped":
                    await redis.StopAsync(ct);
                    break;
                case "paused":
                    await redis.PauseAsync(ct);
                    paused = true;
                    break;
                case "out of memory":
                    var database = host.Services.GetRequiredService<IConnectionMultiplexer>().GetDatabase();
                    Assert.True(await database.StringSetAsync("oom-test:memory", new string('x', 3 * 1024 * 1024)));
                    var limit = await redis.ExecAsync(["redis-cli", "CONFIG", "SET", "maxmemory", "2mb", "maxmemory-policy", "noeviction"], ct);
                    Assert.Equal(0L, limit.ExitCode);
                    Assert.Equal("OK", limit.Stdout.Trim());
                    var failure = await Assert.ThrowsAsync<RedisServerException>(() => database.StringSetAsync("oom-test:probe", "probe"));
                    Assert.Contains("OOM", failure.Message, StringComparison.Ordinal);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(outage));
            }

            var before = arca.Calls("getPersona_v2", FakeArca.RegistryService);

            Assert.Equal(("Padrón directo SA", null), Read(await FindInAsync(host.Services, "30500010912", ct)));
            Assert.Equal(before + 1, arca.Calls("getPersona_v2", FakeArca.RegistryService));
            Assert.Equal(("Padrón directo SA", null), Read(await FindInAsync(host.Services, "30712345671", ct)));
            Assert.Equal(before + 2, arca.Calls("getPersona_v2", FakeArca.RegistryService));
            var warning = Assert.Single(host.Services.GetFakeLogCollector().GetSnapshot(), log =>
                log.Category == typeof(ArcaRegistryCache).FullName && log.Level == LogLevel.Warning);
            if (outage == "out of memory")
                Assert.Contains("OOM", Assert.IsType<RedisServerException>(warning.Exception).Message, StringComparison.Ordinal);
        }
        finally
        {
            if (paused) await redis.UnpauseAsync(CancellationToken.None);
            await ArcaVoucherScenario.RemoveAsync(factory);
        }
    }

    [Fact]
    public async Task A_registry_response_is_returned_once_even_when_redis_fails_while_publishing_it()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var redis = new RedisBuilder("redis:8.6").Build();
        await redis.StartAsync(ct);
        await using var host = factory.WithWebHostBuilder(builder => builder
            .UseSetting("ConnectionStrings:cache", redis.GetConnectionString())
            .UseSetting("Caching:KeyPrefix", $"arca-registry-store:{Guid.CreateVersion7():N}"));
        var arca = host.Services.GetRequiredService<FakeArca>();
        arca.Person = FakeArca.Company with { BusinessName = "Respuesta confirmada SA" };
        await ArcaVoucherScenario.ConnectAsync(factory, authority);
        try
        {
            Assert.Null((await FindInAsync(host.Services, "20123456786", ct)).FailureCode);
            var before = arca.Calls("getPersona_v2", FakeArca.RegistryService);
            arca.Hold();
            var lookup = FindInAsync(host.Services, "30500010912", ct);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(30));
            while (arca.Calls("getPersona_v2", FakeArca.RegistryService) == before)
                await Task.Delay(20, timeout.Token);

            await redis.PauseAsync(ct);
            try
            {
                arca.Release();
                Assert.Equal(("Respuesta confirmada SA", null), Read(await lookup));
                Assert.Equal(before + 1, arca.Calls("getPersona_v2", FakeArca.RegistryService));
            }
            finally
            {
                await redis.UnpauseAsync(CancellationToken.None);
            }
        }
        finally
        {
            arca.Release();
            await ArcaVoucherScenario.RemoveAsync(factory);
        }
    }

    [Fact]
    public async Task Each_person_looks_up_a_few_new_cuits_a_minute_and_repeating_one_does_not_count()
    {
        // Without a connection the lookups that pass the quota stop at «not connected», before ARCA.
        var operatorId = Guid.NewGuid();
        string[] cuits = ["20000000028", "20000000036", "20000000044", "20000000052", "20000000060", "20000000079"];
        foreach (var cuit in cuits) Assert.Equal("Arca.Connection.NotConnected", (await FindAsync(cuit, operatorId)).FailureCode);
        Assert.Equal("Arca.Connection.NotConnected", (await FindAsync(cuits[0], operatorId)).FailureCode);

        Assert.Equal("Arca.Registry.TooManyLookups", (await FindAsync("20000000087", operatorId)).FailureCode);
        Assert.Equal("Arca.Connection.NotConnected", (await FindAsync("20000000087", Guid.NewGuid())).FailureCode);
        // What runs without a person, like the issuance in the background, has no quota.
        Assert.Equal("Arca.Connection.NotConnected", (await FindAsync("20000000087")).FailureCode);
    }

    // H13: whoever waits for another lookup of the same CUIT and runs out of time gets «ARCA no respondió», not an error.
    [Fact]
    public async Task Waiting_too_long_for_another_lookup_of_the_same_cuit_is_arca_not_answering()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var host = factory.WithWebHostBuilder(builder => builder.UseSetting("Caching:WaitSeconds", "1"));
        var arca = host.Services.GetRequiredService<FakeArca>();
        arca.Reset();
        await ArcaVoucherScenario.ConnectAsync(factory, authority);
        try
        {
            // The ticket first, so only the lookup of the registry waits.
            Assert.Null((await FindInHostAsync("20123456786")).FailureCode);
            arca.Hold();
            var first = FindInHostAsync("30500010912");
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                while (arca.Calls("getPersona_v2", FakeArca.RegistryService) < 2) await Task.Delay(20, timeout.Token);
            }

            Assert.Equal("Arca.Connection.Unavailable", (await FindInHostAsync("30500010912")).FailureCode);
            arca.Release();
            await first;
        }
        finally
        {
            arca.Release();
            await ArcaVoucherScenario.RemoveAsync(factory);
        }

        Task<StructuredPartyLookupResponse> FindInHostAsync(string taxId) => FindInAsync(host.Services, taxId, ct);
    }

    public void Dispose() => authority.Dispose();

    private static (string? Name, string? FailureCode) Read(StructuredPartyLookupResponse response) =>
        (response.Name, response.FailureCode);

    private static async Task<StructuredPartyLookupResponse> FindInAsync(IServiceProvider services, string taxId, CancellationToken cancellationToken)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetServices<IStructuredPartyLookup>().Single(lookup => lookup.CatalogKey == "arca.customers")
            .FindAsync(taxId, cancellationToken);
    }

    // With an operator, as a request of that person would ask it; without one, as the work in the background.
    private async Task<StructuredPartyLookupResponse> FindAsync(string taxId, Guid? operatorId = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = operatorId is { } id
            ? new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", id.ToString("D", CultureInfo.InvariantCulture))], "test")) }
            : null;
        try
        {
            return await scope.ServiceProvider.GetServices<IStructuredPartyLookup>().Single(lookup => lookup.CatalogKey == "arca.customers")
                .FindAsync(taxId, TestContext.Current.CancellationToken);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }
}
