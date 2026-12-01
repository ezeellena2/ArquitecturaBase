using System.Net;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Api.IntegrationTests.TestFeatures;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.ValueObjects;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Helpdesk;

/// <summary>
/// «Mis pedidos» por HTTP sobre PostgreSQL: permisos y alcance, la búsqueda en los títulos, los filtros, los órdenes del
/// diseño y un paginado estable. Cada test lista con una cuenta nueva, así sólo ve sus pedidos (o los busca por una marca
/// propia con «De todos»), y borra lo que sembró. Exporta una página de «Míos» y otra de «De todos».
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class HelpdeskRequestListTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Requests = "/api/helpdesk/requests";
    private readonly List<Guid> seeded = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public async ValueTask DisposeAsync()
    {
        if (seeded.Count == 0) return;
        await factory.InTransactionAsync(async services =>
        {
            var db = services.GetRequiredService<ApplicationDbContext>();
            db.RemoveRange(await db.Set<HelpdeskRequest>().Where(request => seeded.Contains(request.Id)).ToListAsync(Ct));
        });
    }

    [Fact]
    public async Task The_list_answers_401_without_a_session_403_without_permission_or_readall_and_200_with_readall()
    {
        using var anonymous = factory.CreateClient();
        var (outsider, _) = await AccountAsync(factory, []);
        var (requester, _) = await AccountAsync(factory, [HelpdeskPermissions.Request]);
        var (reader, _) = await AccountAsync(factory, [HelpdeskPermissions.ReadAll]);

        using var withoutSession = await anonymous.GetAsync(Requests, Ct);
        using var withoutPermission = await outsider.GetAsync(Requests, Ct);
        using var allWithoutReadAll = await requester.GetAsync(Requests + "?scope=all", Ct);
        using var mine = await requester.GetAsync(Requests, Ct);
        using var all = await reader.GetAsync(Requests + "?scope=all", Ct);

        Assert.Equal(
            (HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.OK, HttpStatusCode.OK),
            (withoutSession.StatusCode, withoutPermission.StatusCode, allWithoutReadAll.StatusCode, mine.StatusCode, all.StatusCode));
        Assert.Equal("Helpdesk.Request.ReadAllForbidden", (await allWithoutReadAll.ReadJsonAsync()).GetProperty("code").GetString());
        Assert.Contains("no-store", mine.Headers.CacheControl?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_the_module_off_the_list_answers_404()
    {
        await using var off = factory.WithWebHostBuilder(builder => builder
            .UseSetting("Helpdesk:Jira:BaseUrl", "")
            .UseSetting("Helpdesk:Jira:ApiToken", "")
            .UseSetting("Helpdesk:CustomerLabel", ""));
        var (person, _) = await AccountAsync(off, [HelpdeskPermissions.Request]);

        using var response = await person.GetAsync(Requests, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("sort=description", "sort")]
    [InlineData("scope=everyone", "scope")]
    [InlineData("state=closed", "state")]
    [InlineData("pageSize=101", "pageSize")]
    public async Task An_invalid_query_answers_400_on_its_field(string query, string field)
    {
        var (person, _) = await AccountAsync(factory, [HelpdeskPermissions.ReadAll]);

        using var response = await person.GetAsync($"{Requests}?{query}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await response.ReadJsonAsync()).GetProperty("errors").TryGetProperty(field, out _));
    }

    [Fact]
    public async Task Mine_brings_only_the_requests_of_the_person_without_who_asked()
    {
        var (person, personId) = await AccountAsync(factory, [HelpdeskPermissions.ReadAll]);
        await SeedAsync(personId, "No guarda el formulario", ticket: "SOP-131", state: HelpdeskRequestState.Received);
        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await SeedAsync(personId, "Exportar a planilla", HelpdeskRequestType.Improvement);
        await SeedAsync(Guid.CreateVersion7(), "El pedido de otra persona", requesterName: "Bruno Pruebas");

        using var response = await person.GetAsync(Requests, Ct);
        await ResponseContractCapture.WriteAsync(response, "helpdesk-requests-mine", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var page = await response.ReadJsonAsync();
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        var items = page.GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(["Exportar a planilla", "No guarda el formulario"], items.Select(item => item.GetProperty("title").GetString()));
        Assert.All(items, item => Assert.True(
            !item.TryGetProperty("requesterName", out var name) || name.ValueKind == JsonValueKind.Null));
        var received = items[1];
        Assert.Equal(("SOP-131", "problem", "received"),
            (received.GetProperty("ticketKey").GetString(), received.GetProperty("type").GetString(), received.GetProperty("state").GetString()));
        Assert.Equal(JsonValueKind.Null, items[0].GetProperty("ticketKey").ValueKind);
        Assert.Equal(("improvement", "sending"), (items[0].GetProperty("type").GetString(), items[0].GetProperty("state").GetString()));
    }

    [Fact]
    public async Task Everyone_with_readall_brings_the_requests_of_every_person_with_who_asked()
    {
        var (reader, readerId) = await AccountAsync(factory, [HelpdeskPermissions.ReadAll]);
        var marker = Marker();
        await SeedAsync(readerId, $"No carga la lista {marker}", ticket: "SOP-140", state: HelpdeskRequestState.Received, requesterName: "Ana Pruebas");
        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        await SeedAsync(Guid.CreateVersion7(), $"Filtrar por fecha {marker}", HelpdeskRequestType.Improvement, requesterName: "Bruno Pruebas");

        using var response = await reader.GetAsync($"{Requests}?scope=all&search={marker}", Ct);
        await ResponseContractCapture.WriteAsync(response, "helpdesk-requests-all", Ct, environment: HelpdeskTestModule.HttpExamplesOutput);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var items = (await response.ReadJsonAsync()).GetProperty("items").EnumerateArray().ToArray();
        Assert.Equal(["Bruno Pruebas", "Ana Pruebas"], items.Select(item => item.GetProperty("requesterName").GetString()));
    }

    [Fact]
    public async Task The_search_looks_in_the_titles_without_case_and_with_literal_wildcards_and_the_filters_narrow_by_type_and_state()
    {
        var (person, personId) = await AccountAsync(factory, [HelpdeskPermissions.Request]);
        await SeedAsync(personId, "Exportar a PLANILLA", HelpdeskRequestType.Improvement);
        await SeedAsync(personId, "Planilla sin totales", ticket: "SOP-7", state: HelpdeskRequestState.Received);
        await SeedAsync(personId, "Falla al 100% de carga", state: HelpdeskRequestState.Failed);
        await SeedAsync(personId, "Falla al 1000 de carga");

        Assert.Equal(["Exportar a PLANILLA", "Planilla sin totales"], await TitlesAsync(person, "search=planilla&sort=title"));
        Assert.Equal(["Falla al 100% de carga"], await TitlesAsync(person, "search=100%25"));
        Assert.Equal(["Exportar a PLANILLA"], await TitlesAsync(person, "type=improvement"));
        Assert.Equal(["Planilla sin totales"], await TitlesAsync(person, "state=received"));
        Assert.Equal(["Falla al 100% de carga"], await TitlesAsync(person, "type=problem&state=failed"));
    }

    [Fact]
    public async Task By_default_the_most_recent_request_goes_first()
    {
        var (person, personId) = await AccountAsync(factory, [HelpdeskPermissions.Request]);
        foreach (var title in new[] { "Primero", "Segundo", "Tercero" })
        {
            await SeedAsync(personId, title);
            factory.Clock.Advance(TimeSpan.FromSeconds(1));
        }

        Assert.Equal(["Tercero", "Segundo", "Primero"], await TitlesAsync(person, ""));
        Assert.Equal(["Primero", "Segundo", "Tercero"], await TitlesAsync(person, "sort=createdAtUtc"));
    }

    [Fact]
    public async Task The_ticket_number_puts_sop_99_before_sop_100_and_the_requests_without_a_ticket_last_in_both_directions()
    {
        var (person, personId) = await AccountAsync(factory, [HelpdeskPermissions.Request]);
        var offset = Random.Shared.Next(1, 1_000_000) * 1000;
        await SeedAsync(personId, "Sin ticket");
        await SeedAsync(personId, "Cien", ticket: $"SOP-{offset + 100}");
        await SeedAsync(personId, "Noventa y nueve", ticket: $"SOP-{offset + 99}");

        Assert.Equal(["Noventa y nueve", "Cien", "Sin ticket"], await TitlesAsync(person, "sort=ticketNumber"));
        Assert.Equal(["Cien", "Noventa y nueve", "Sin ticket"], await TitlesAsync(person, "sort=-ticketNumber"));
    }

    [Fact]
    public async Task The_state_goes_sending_received_failed_and_the_type_improvement_before_problem()
    {
        var (person, personId) = await AccountAsync(factory, [HelpdeskPermissions.Request]);
        await SeedAsync(personId, "Fallido", state: HelpdeskRequestState.Failed);
        await SeedAsync(personId, "Recibido", HelpdeskRequestType.Improvement, ticket: "SOP-" + Random.Shared.Next(1, int.MaxValue),
            state: HelpdeskRequestState.Received);
        await SeedAsync(personId, "Enviando");

        Assert.Equal(["Enviando", "Recibido", "Fallido"], await TitlesAsync(person, "sort=state"));
        Assert.Equal(["Fallido", "Recibido", "Enviando"], await TitlesAsync(person, "sort=-state"));
        Assert.Equal("Recibido", (await TitlesAsync(person, "sort=type"))[0]);
        Assert.Equal("Recibido", (await TitlesAsync(person, "sort=-type"))[^1]);
    }

    [Fact]
    public async Task With_equal_dates_the_pages_neither_repeat_nor_skip_requests()
    {
        var (person, personId) = await AccountAsync(factory, [HelpdeskPermissions.Request]);
        var titles = Enumerable.Range(1, 5).Select(index => $"Mismo momento {index}").ToArray();
        foreach (var title in titles) await SeedAsync(personId, title);

        string?[] paged = [.. await TitlesAsync(person, "pageSize=2&page=1"), .. await TitlesAsync(person, "pageSize=2&page=2"),
            .. await TitlesAsync(person, "pageSize=2&page=3")];

        Assert.Equal(titles.Order(StringComparer.Ordinal), paged.Order(StringComparer.Ordinal).ToArray());
        Assert.Equal(paged, await TitlesAsync(person, "pageSize=5"));
    }

    [Fact]
    public async Task The_openapi_document_declares_the_list_with_its_query_and_its_rows()
    {
        var document = await OpenApiTests.ReadDocumentAsync(factory);

        var list = document.GetProperty("paths").GetProperty(Requests).GetProperty("get");
        // Query records are bound without case; the document names them as declared.
        Assert.Equal(["page", "pagesize", "scope", "search", "sort", "state", "type"],
            list.GetProperty("parameters").EnumerateArray().Select(parameter => parameter.GetProperty("name").GetString()!.ToLowerInvariant())
                .Order(StringComparer.Ordinal));
        var responses = list.GetProperty("responses");
        Assert.True(responses.TryGetProperty("400", out _));
        var page = responses.GetProperty("200").GetProperty("content").GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString();
        Assert.Contains("HelpdeskRequestListItemResponse", page, StringComparison.Ordinal);
    }

    private static async Task<string?[]> TitlesAsync(HttpClient client, string query)
    {
        using var response = await client.GetAsync($"{Requests}?{query}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return [.. (await response.ReadJsonAsync()).GetProperty("items").EnumerateArray().Select(item => item.GetProperty("title").GetString())];
    }

    private static string Marker() => "marca" + Guid.NewGuid().ToString("N")[..12];

    private async Task SeedAsync(Guid requester, string title, HelpdeskRequestType type = HelpdeskRequestType.Problem, string? ticket = null,
        HelpdeskRequestState state = HelpdeskRequestState.Sending, string requesterName = "Ana Pruebas")
    {
        var now = factory.Clock.GetUtcNow().UtcDateTime;
        var request = HelpdeskRequest.Create(type, title, "Lo que pasó.", requester, requesterName, "ana@example.com", "Pedidos", "/orders",
            null, "abc1234", [], now).Value;
        if (ticket is not null) Assert.True(request.RecordTicket(ticket).IsSuccess);
        if (state == HelpdeskRequestState.Received) Assert.True(request.MarkReceived().IsSuccess);
        for (var attempt = 0; state == HelpdeskRequestState.Failed && attempt < HelpdeskRequest.FailedFromAttempt; attempt++) request.RecordFailure(now);
        Assert.Equal(state, request.State);

        await factory.InTransactionAsync(services =>
        {
            services.GetRequiredService<IHelpdeskRequestRepository>().Add(request);
            return Task.CompletedTask;
        });
        seeded.Add(request.Id);
    }

    // The account is created in the database of the shared factory, which the hosts made with WithWebHostBuilder also use.
    private async Task<(HttpClient Client, Guid Id)> AccountAsync(WebApplicationFactory<Program> api, IReadOnlyCollection<string> permissions)
    {
        var id = await factory.InTransactionAsync(async services =>
        {
            var role = "helpdesk-" + Guid.NewGuid().ToString("N");
            await services.GetRequiredService<IRoleRepository>().CreateAsync(role, null, permissions, Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(TestEmails.Unique("helpdesk")).Value, null, false, null, "es", Ct);
            await users.SetRolesAsync(user.Id, [role], Ct);
            return user.Id;
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Add(TestAuthHandler.UserIdHeader, id.ToString());
        return (client, id);
    }
}
