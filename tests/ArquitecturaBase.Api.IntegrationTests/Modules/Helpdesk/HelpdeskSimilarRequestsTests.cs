using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Helpdesk;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// <c>GET api/helpdesk/requests/similar</c> sobre PostgreSQL: busca sólo en la base de la instalación, entre pedidos abiertos
/// (de cualquiera, incluidos los propios), hasta 3 ordenados por parecido (<c>ts_rank</c>), ignorando tildes y mayúsculas y con
/// prefijo por palabra, sin tocar Jira. Exporta <c>helpdesk-similar</c> para el front.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskSimilarRequestsTests(ApiFactory factory)
{
    private const string SimilarUrl = "/api/helpdesk/requests/similar";
    private readonly List<Guid> seeded = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Similar_requests_check_auth_validation_and_module_off_and_return_at_most_three_open_ranked_matches()
    {
        var jira = new SimulatedJira(factory.Clock, HelpdeskTestModule.AccountEmail, HelpdeskTestModule.ApiToken);
        await using var host = Host(jira);
        using var anonymous = host.CreateClient();
        var (outsider, _) = await AccountAsync(host, []);
        var (ana, anaId) = await AccountAsync(host, [HelpdeskPermissions.Request]);
        var (_, luisId) = await AccountAsync(host, [HelpdeskPermissions.Request]);

        // Término único en la descripción para aislar este escenario en la base compartida sin ensuciar los títulos exportados.
        var token = "escenario" + Guid.CreateVersion7().ToString("N")[..8];

        await using var off = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));
        var (offClient, _) = await AccountAsync(off, [HelpdeskPermissions.Request]);

        try
        {
            // Cerrados o sin recibir: nunca aparecen aunque coincidan todas las palabras.
            await SeedAsync(luisId, "Luis Gómez", "Los totales de facturación no coinciden", $"Error en facturas ({token}).", HelpdeskRequestState.Sending, withTicket: false);
            await SeedAsync(luisId, "Luis Gómez", "Los totales de facturación no coinciden", $"Error en facturas ({token}).", HelpdeskRequestState.Failed, withTicket: false);
            await SeedAsync(luisId, "Luis Gómez", "Los totales de facturación no coinciden", $"Error en facturas ({token}).", HelpdeskRequestState.Received, withTicket: true, HelpdeskTicketStatus.Done);
            await SeedAsync(luisId, "Luis Gómez", "Los totales de facturación no coinciden", $"Error en facturas ({token}).", HelpdeskRequestState.Received, withTicket: true, HelpdeskTicketStatus.Deleted);

            // Cuatro abiertos: uno de Luis con tres coincidencias («En curso»), uno propio de Ana con dos («Recibido»),
            // otro de Luis con una (más reciente) y un cuarto más viejo que queda afuera por el tope de 3.
            var bestMatch = await SeedAsync(
                luisId,
                "Luis Gómez",
                "Los totales del tablero no coinciden",
                $"En las facturas exportadas tampoco coinciden ({token}).",
                HelpdeskRequestState.Received,
                withTicket: true,
                HelpdeskTicketStatus.InProgress,
                minutesAgo: 30);
            var secondMatch = await SeedAsync(
                anaId,
                "Ana Pruebas",
                "El tablero muestra mal las facturas",
                $"Revisar listado principal ({token}).",
                HelpdeskRequestState.Received,
                withTicket: true,
                HelpdeskTicketStatus.ToDo,
                minutesAgo: 20);
            var thirdNewer = await SeedAsync(
                luisId,
                "Luis Gómez",
                "Problema al descargar comprobante",
                $"Aparece en el período actual ({token}).",
                HelpdeskRequestState.Received,
                withTicket: true,
                ticketStatus: null,
                minutesAgo: 5);
            await SeedAsync(
                luisId,
                "Luis Gómez",
                "Consulta general de exportación",
                $"Detalle secundario ({token}).",
                HelpdeskRequestState.Received,
                withTicket: true,
                ticketStatus: null,
                minutesAgo: 40);

            var jiraCallsBefore = jira.CallsReceived;

            using var unauth = await anonymous.GetAsync($"{SimilarUrl}?title=totales", Ct);
            using var forbidden = await outsider.GetAsync($"{SimilarUrl}?title=totales", Ct);
            using var disabled = await offClient.GetAsync($"{SimilarUrl}?title=totales", Ct);
            using var tooShort = await ana.GetAsync($"{SimilarUrl}?title=ab", Ct);
            using var onlySigns = await ana.GetAsync($"{SimilarUrl}?title=%3F%21%2A", Ct);

            Assert.Equal(
                (HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.NotFound, HttpStatusCode.BadRequest, HttpStatusCode.OK),
                (unauth.StatusCode, forbidden.StatusCode, disabled.StatusCode, tooShort.StatusCode, onlySigns.StatusCode));
            Assert.True((await tooShort.ReadJsonAsync()).GetProperty("errors").TryGetProperty("title", out _));
            Assert.Equal(0, (await onlySigns.ReadJsonAsync()).GetArrayLength());

            // Mayúsculas, tildes («TÓTALES») y prefijo («factur» encuentra «facturas»).
            var query = Uri.EscapeDataString($"TÓTALES factur {token}");
            using var ok = await ana.GetAsync($"{SimilarUrl}?title={query}", Ct);
            await ResponseContractCapture.WriteAsync(ok, "helpdesk-similar", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
            var items = (await ok.ReadJsonAsync()).EnumerateArray().ToArray();
            Assert.Equal(3, items.Length);
            Assert.Equal([bestMatch.Id, secondMatch.Id, thirdNewer.Id], items.Select(item => item.GetProperty("id").GetGuid()));
            Assert.Equal([bestMatch.TicketKey, secondMatch.TicketKey, thirdNewer.TicketKey], items.Select(item => item.GetProperty("ticketKey").GetString()));
            Assert.Equal(
                ["Los totales del tablero no coinciden", "El tablero muestra mal las facturas", "Problema al descargar comprobante"],
                items.Select(item => item.GetProperty("title").GetString()));
            Assert.Equal(["inProgress", "received", "received"], items.Select(item => item.GetProperty("state").GetString()));
            Assert.Equal(jiraCallsBefore, jira.CallsReceived);
        }
        finally
        {
            await CleanupAsync();
        }
    }

    private WebApplicationFactory<Program> Host(SimulatedJira jira) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => HelpdeskTestModule.UseJira(services, jira)));

    private async Task<(HttpClient Client, Guid UserId)> AccountAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("helpdesk-similar")).Value, null, false, "Persona Pruebas", "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, id);
    }

    private async Task<(Guid Id, string? TicketKey)> SeedAsync(
        Guid requesterId,
        string requesterName,
        string title,
        string description,
        HelpdeskRequestState state,
        bool withTicket,
        HelpdeskTicketStatus? ticketStatus = null,
        int minutesAgo = 10)
    {
        var createdAt = factory.Clock.GetUtcNow().UtcDateTime.AddMinutes(-minutesAgo);
        var request = HelpdeskRequest.Create(
            HelpdeskRequestType.Problem,
            title,
            description,
            requesterId,
            requesterName,
            "persona@example.com",
            "Pedidos",
            "/orders",
            null,
            "abc1234",
            [],
            createdAt).Value;

        string? ticketKey = null;
        if (state == HelpdeskRequestState.Failed)
        {
            for (var i = 0; i < HelpdeskRequest.FailedFromAttempt; i++) request.RecordFailure(createdAt);
        }
        else if (withTicket)
        {
            ticketKey = $"SOP-{Random.Shared.Next(10000, 99999999)}";
            Assert.True(request.RecordTicket(ticketKey).IsSuccess);
            if (state == HelpdeskRequestState.Received)
            {
                Assert.True(request.MarkReceived().IsSuccess);
                if (ticketStatus is HelpdeskTicketStatus.Deleted) request.MarkDeletedInJira(createdAt);
                else if (ticketStatus is { } liveStatus) request.SyncTicket(liveStatus, [], createdAt, liveStatus == HelpdeskTicketStatus.Done ? createdAt : null);
            }
        }

        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        await factory.ExecuteDbContextAsync(db =>
            db.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE \"HelpdeskRequests\" SET \"CreatedAtUtc\" = {createdAt} WHERE \"Id\" = {request.Id}",
                Ct));
        seeded.Add(request.Id);
        return (request.Id, ticketKey);
    }

    private Task CleanupAsync() => factory.InTransactionAsync(async services =>
    {
        if (seeded.Count == 0) return;
        var ids = seeded.ToArray();
        var db = services.GetRequiredService<ApplicationDbContext>();
        var rows = await db.Set<HelpdeskRequest>().Where(x => ids.Contains(x.Id)).ToListAsync(Ct);
        db.RemoveRange(rows);
    });
}
