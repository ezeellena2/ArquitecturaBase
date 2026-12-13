using System.Net;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Domain.Authorization;

namespace ArquitecturaBase.Api.IntegrationTests.Persistence;

/// <summary>
/// R2, consultas constantes (paso 16 de la revisión integral del 12/12): una lista hace las mismas sentencias con 2 filas
/// que con 25, sin guardados intermedios. Una lectura por fila dentro de un bucle pasa de 3 a 26 y la guarda falla.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class ConstantQueryCountTests(ApiFactory factory)
{
    private const int Few = 2;
    private const int Many = 25;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_user_list_runs_the_same_statements_for_two_accounts_as_for_twenty_five()
    {
        using var client = factory.CreateClient();
        var admin = await AdminUsersApi.WithTestSessionAsync(factory, client);
        var token = Guid.NewGuid().ToString("N")[..12];
        var route = $"/api/users?search=constante{token}&pageSize={Many}";

        await AddAccountsAsync(admin, token, 0, Few);
        var few = await CountAsync(admin, route, Few);
        await AddAccountsAsync(admin, token, Few, Many);
        var many = await CountAsync(admin, route, Many);

        Assert.Equal(few, many);
    }

    [Fact]
    public async Task The_paged_role_list_runs_the_same_statements_for_two_roles_as_for_twenty_five()
    {
        using var client = factory.CreateClient();
        var admin = await AdminUsersApi.WithTestSessionAsync(factory, client);
        var token = Guid.NewGuid().ToString("N")[..12];
        var route = $"/api/roles/paged?search=constante{token}&pageSize={Many}";

        await AddRolesAsync(admin, token, 0, Few);
        var few = await CountAsync(admin, route, Few);
        await AddRolesAsync(admin, token, Few, Many);
        var many = await CountAsync(admin, route, Many);

        Assert.Equal(few, many);
    }

    // Lo que cuesta la página, con la caché ya caliente por un pedido anterior: las sentencias y ningún SAVEPOINT.
    private async Task<int> CountAsync(AdminUsersApi admin, string route, int expectedItems)
    {
        using (var warm = await admin.SendAsync(HttpMethod.Get, route))
        {
            Assert.Equal(HttpStatusCode.OK, warm.StatusCode);
            Assert.Equal(expectedItems, (await warm.ReadJsonAsync()).GetProperty("items").GetArrayLength());
        }

        using var sql = factory.CaptureSqlCommands();
        using var response = await admin.SendAsync(HttpMethod.Get, route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        sql.AssertNoSavepoints();
        return sql.Count;
    }

    private static async Task AddAccountsAsync(AdminUsersApi admin, string token, int from, int to)
    {
        for (var index = from; index < to; index++)
        {
            await admin.CreateVerifiedAccountAsync(TestEmails.Unique($"constante{token}{index:00}"), phone: null,
                displayName: $"Constante {token} {index:00}");
        }
    }

    private static async Task AddRolesAsync(AdminUsersApi admin, string token, int from, int to)
    {
        for (var index = from; index < to; index++)
        {
            using var created = await admin.SendAsync(HttpMethod.Post, "/api/roles", new
            {
                name = $"constante{token} {index:00}",
                permissions = new[] { Permissions.Users.Read },
            });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
    }
}
