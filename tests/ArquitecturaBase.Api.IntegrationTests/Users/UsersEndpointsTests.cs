using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using System.Net;
using System.Text.Json;
using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.ValueObjects;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Users;

[Collection(ApiTestGroup.Name)]
public sealed class UsersEndpointsTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Me_returns_the_profile_roles_and_permissions_of_the_token_owner()
    {
        using var client = factory.CreateClient();
        var email = TestEmails.Unique("me");
        var tokens = await client.LoginAsync(factory, email);

        using var response = await client.GetWithTokenAsync("/api/me", tokens.AccessToken);
        var me = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal("es", me.GetProperty("culture").GetString());
        Assert.Equal("America/Argentina/Buenos_Aires", me.GetProperty("timeZoneId").GetString());
        Assert.Equal(["User"], Strings(me, "roles"));
        Assert.Empty(Strings(me, "permissions"));
    }

    [Fact]
    public async Task Admin_gets_every_permission()
    {
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        using var response = await client.GetWithTokenAsync("/api/me", tokens.AccessToken);
        var me = await response.ReadJsonAsync();

        Assert.Contains("Admin", Strings(me, "roles"));
        Assert.Equal(factory.Services.GetRequiredService<IPermissionCatalog>().All.Order(StringComparer.Ordinal), Strings(me, "permissions"));
    }

    [Fact]
    public async Task Me_without_a_token_returns_a_401_problem()
    {
        using var client = factory.CreateClient();

        using var response = await client.SendAsync(HttpMethod.Get, "/api/me");
        var problem = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Http.Unauthorized", problem.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Users_list_requires_the_users_read_permission()
    {
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, TestEmails.Unique("nolist"));

        using var response = await client.GetWithTokenAsync("/api/users", tokens.AccessToken, language: "es");
        var problem = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Http.Forbidden", problem.GetProperty("code").GetString());
        Assert.Equal("No tenés permiso para realizar esta acción.", problem.GetProperty("detail").GetString());
    }

    /// <summary>
    /// Un rol guardado antes de las inclusiones, con «Administrar usuarios» y sin «Ver usuarios» (directo, sin pasar por
    /// RoleService): lo incluye igual, sin migración.
    /// </summary>
    [Fact]
    public async Task A_role_saved_with_only_manage_users_lists_users_without_a_migration()
    {
        var email = TestEmails.Unique("soloadministrar");
        var roleName = "solo-administrar-" + Guid.NewGuid().ToString("N")[..8];
        var roleId = await factory.InTransactionAsync(async services =>
        {
            var id = await services.GetRequiredService<IRoleRepository>().CreateAsync(roleName, null, [Permissions.Users.Manage], Ct);
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(email).Value, phone: null, phoneConfirmed: false, displayName: null, "es", Ct);
            await users.SetRolesAsync(user.Id, [roleName], Ct);
            return id;
        });
        var stored = await factory.ExecuteDbContextAsync(db => db.RoleClaims
            .Where(claim => claim.RoleId == roleId).Select(claim => claim.ClaimValue).ToListAsync(Ct));
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, email);

        using var response = await client.GetWithTokenAsync("/api/users", tokens.AccessToken);

        Assert.Equal([Permissions.Users.Manage], stored);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Admin_lists_users_with_search_sort_and_paging()
    {
        var prefix = TestEmails.Unique("list").Split('@')[0];
        await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            await users.CreateAsync(Email.Create(prefix + "-a@example.com").Value, "Ana", "es", Ct);
            await users.CreateAsync(Email.Create(prefix + "-b@example.com").Value, "Beto", "es", Ct);
        });
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        using var response = await client.GetWithTokenAsync($"/api/users?search={prefix}&sort=-email&pageSize=1", tokens.AccessToken);
        var page = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(prefix + "-b@example.com", Assert.Single(page.GetProperty("items").EnumerateArray()).GetProperty("email").GetString());
        Assert.Equal(2, page.GetProperty("totalCount").GetInt32());
        Assert.True(page.GetProperty("hasNext").GetBoolean());
    }

    [Fact]
    public async Task Users_with_equal_sort_values_use_their_ids_to_keep_pages_stable()
    {
        var prefix = TestEmails.Unique("sorttie").Split('@')[0];
        var ids = await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            var first = await users.CreateAsync(Email.Create(prefix + "-a@example.com").Value, "Igual", "es", Ct);
            var second = await users.CreateAsync(Email.Create(prefix + "-b@example.com").Value, "Igual", "es", Ct);
            return new[] { first.Id, second.Id };
        });

        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        using var firstResponse = await client.GetWithTokenAsync(
            $"/api/users?search={prefix}&sort=displayName&pageSize=1&page=1", tokens.AccessToken);
        using var secondResponse = await client.GetWithTokenAsync(
            $"/api/users?search={prefix}&sort=displayName&pageSize=1&page=2", tokens.AccessToken);
        var firstPage = await firstResponse.ReadJsonAsync();
        var secondPage = await secondResponse.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, secondResponse.StatusCode);
        Assert.Equal(2, firstPage.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, secondPage.GetProperty("totalCount").GetInt32());
        Guid[] actualIds =
        [
            Guid.Parse(Assert.Single(firstPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetString()!),
            Guid.Parse(Assert.Single(secondPage.GetProperty("items").EnumerateArray()).GetProperty("id").GetString()!),
        ];
        Assert.Equal(ids.Order(), actualIds);
    }

    // OT1-C: «WhatsApp» sorts by the saved number and «Verificado» by whether the person already signed in with it. An account
    // without a number has neither (the table shows «—») and goes last in both directions.
    [Fact]
    public async Task Users_sort_by_whatsapp_and_verified_with_accounts_without_a_number_last()
    {
        var prefix = TestEmails.Unique("sortphone").Split('@')[0];
        PhoneNumber[] phones = [.. new[] { TestPhones.Unique(), TestPhones.Unique() }.OrderBy(phone => phone.Value, StringComparer.Ordinal)];
        await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            // The lower number already signed in with it; the higher one was loaded by an admin and is not verified yet.
            await users.CreateAsync(Email.Create(prefix + "-low@example.com").Value, phones[0], phoneConfirmed: true, "Bajo", "es", Ct);
            await users.CreateAsync(Email.Create(prefix + "-high@example.com").Value, phones[1], phoneConfirmed: false, "Alto", "es", Ct);
            await users.CreateAsync(Email.Create(prefix + "-none@example.com").Value, "Sin número", "es", Ct);
        });
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);
        async Task<string[]> Sorted(string sort)
        {
            using var response = await client.GetWithTokenAsync($"/api/users?search={prefix}&sort={sort}", tokens.AccessToken);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return [.. Emails(await response.ReadJsonAsync()).Select(email => email[(prefix.Length + 1)..^"@example.com".Length])];
        }

        Assert.Equal(["low", "high", "none"], await Sorted("whatsapp"));
        Assert.Equal(["high", "low", "none"], await Sorted("-whatsapp"));
        Assert.Equal(["high", "low", "none"], await Sorted("verified"));
        Assert.Equal(["low", "high", "none"], await Sorted("-verified"));
    }

    [Fact]
    public async Task Sorting_by_a_field_outside_the_whitelist_is_rejected()
    {
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        using var response = await client.GetWithTokenAsync("/api/users?sort=passwordHash", tokens.AccessToken, language: "es");
        var problem = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("No se puede ordenar por ese campo.", problem.GetProperty("errors").GetProperty("sort")[0].GetString());
    }

    [Fact]
    public async Task Filtering_by_status_brings_only_the_matching_users()
    {
        var prefix = TestEmails.Unique("bystatus").Split('@')[0];
        await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            await users.CreateAsync(Email.Create(prefix + "-on@example.com").Value, "Activa", "es", Ct);
            var off = await users.CreateAsync(Email.Create(prefix + "-off@example.com").Value, "Inactivo", "es", Ct);
            await users.SetActiveAsync(off.Id, isActive: false, Ct);
        });
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        using var response = await client.GetWithTokenAsync($"/api/users?search={prefix}&isActive=false", tokens.AccessToken);
        var page = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([prefix + "-off@example.com"], Emails(page));
    }

    [Fact]
    public async Task Filtering_by_role_brings_only_the_users_that_have_it()
    {
        var prefix = TestEmails.Unique("byrole").Split('@')[0];
        await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            await users.CreateAsync(Email.Create(prefix + "-plain@example.com").Value, "Sin rol", "es", Ct);
            var boss = await users.CreateAsync(Email.Create(prefix + "-boss@example.com").Value, "Con rol", "es", Ct);
            await users.SetRolesAsync(boss.Id, [SystemRoles.Admin], Ct);
        });
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        // En minúsculas a propósito: el filtro compara por el nombre normalizado, que es el que tiene índice.
        using var response = await client.GetWithTokenAsync($"/api/users?search={prefix}&role=admin", tokens.AccessToken);
        var page = await response.ReadJsonAsync();

        Assert.Equal([prefix + "-boss@example.com"], Emails(page));
    }

    [Fact]
    public async Task Filtering_by_several_roles_brings_whoever_has_any_of_them_once()
    {
        var prefix = TestEmails.Unique("byroles").Split('@')[0];
        await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            // Una cuenta nueva nace con User: se le saca.
            var plain = await users.CreateAsync(Email.Create(prefix + "-plain@example.com").Value, "Sin rol", "es", Ct);
            await users.SetRolesAsync(plain.Id, [], Ct);
            var admin = await users.CreateAsync(Email.Create(prefix + "-admin@example.com").Value, "Con uno", "es", Ct);
            await users.SetRolesAsync(admin.Id, [SystemRoles.Admin], Ct);
            var both = await users.CreateAsync(Email.Create(prefix + "-both@example.com").Value, "Con los dos", "es", Ct);
            await users.SetRolesAsync(both.Id, [SystemRoles.Admin, SystemRoles.User], Ct);
            var user = await users.CreateAsync(Email.Create(prefix + "-user@example.com").Value, "Con el otro", "es", Ct);
            await users.SetRolesAsync(user.Id, [SystemRoles.User], Ct);
        });
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        // El parámetro se repite. Uno que no existe no suma ni quita a nadie.
        using var response = await client.GetWithTokenAsync(
            $"/api/users?search={prefix}&sort=email&role=admin&role={SystemRoles.User}&role=NoExisteEsteRol", tokens.AccessToken);
        using var empty = await client.GetWithTokenAsync("/api/users?role=admin&role=", tokens.AccessToken, language: "es");

        Assert.Equal([prefix + "-admin@example.com", prefix + "-both@example.com", prefix + "-user@example.com"], Emails(await response.ReadJsonAsync()));
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal("Este campo es obligatorio.", (await empty.ReadJsonAsync()).GetProperty("errors").GetProperty("role")[0].GetString());
    }

    [Fact]
    public async Task A_role_that_does_not_exist_returns_an_empty_list_and_not_a_400()
    {
        // Decisión: el código de respuesta no cuenta qué roles existen. Un rol desconocido no tiene a nadie.
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        using var response = await client.GetWithTokenAsync("/api/users?role=NoExisteEsteRol", tokens.AccessToken);
        var page = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(page.GetProperty("items").EnumerateArray());
        Assert.Equal(0, page.GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task A_role_filter_with_no_value_is_a_400()
    {
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        using var response = await client.GetWithTokenAsync("/api/users?role=", tokens.AccessToken, language: "es");
        var problem = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Este campo es obligatorio.", problem.GetProperty("errors").GetProperty("role")[0].GetString());
    }

    [Fact]
    public async Task The_three_filters_intersect()
    {
        var prefix = TestEmails.Unique("trio").Split('@')[0];
        await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            // Los tres viejos: uno que solo falla por la fecha, uno por el estado y uno por el rol.
            var oldBoss = await users.CreateAsync(Email.Create(prefix + "-old@example.com").Value, "Viejo", "es", Ct);
            await users.SetRolesAsync(oldBoss.Id, [SystemRoles.Admin], Ct);
        });

        factory.Clock.Advance(TimeSpan.FromDays(30));

        await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            var off = await users.CreateAsync(Email.Create(prefix + "-off@example.com").Value, "Apagado", "es", Ct);
            await users.SetRolesAsync(off.Id, [SystemRoles.Admin], Ct);
            await users.SetActiveAsync(off.Id, isActive: false, Ct);
            await users.CreateAsync(Email.Create(prefix + "-plain@example.com").Value, "Sin rol", "es", Ct);
            var match = await users.CreateAsync(Email.Create(prefix + "-ok@example.com").Value, "El único", "es", Ct);
            await users.SetRolesAsync(match.Id, [SystemRoles.Admin], Ct);
        });

        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        using var byAge = await client.GetWithTokenAsync(
            $"/api/users?search={prefix}&createdWithinDays=7&sort=email", tokens.AccessToken);
        using var byAll = await client.GetWithTokenAsync(
            $"/api/users?search={prefix}&isActive=true&role=Admin&createdWithinDays=7", tokens.AccessToken);

        // La fecha sola deja fuera al viejo y a nadie más.
        Assert.Equal(
            [prefix + "-off@example.com", prefix + "-ok@example.com", prefix + "-plain@example.com"],
            Emails(await byAge.ReadJsonAsync()));
        // Los tres juntos se intersecan: activo, con el rol y reciente.
        Assert.Equal([prefix + "-ok@example.com"], Emails(await byAll.ReadJsonAsync()));
    }

    [Fact]
    public async Task The_list_brings_the_roles_of_each_user()
    {
        // La tabla los muestra: sin esto habría que abrir el diálogo de roles fila por fila para saber
        // quién es qué.
        var prefix = TestEmails.Unique("withroles").Split('@')[0];
        await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            var user = await users.CreateAsync(Email.Create(prefix + "@example.com").Value, "Con roles", "es", Ct);
            await users.SetRolesAsync(user.Id, [SystemRoles.Admin, SystemRoles.User], Ct);
        });
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, ApiFactory.AdminEmail);

        using var response = await client.GetWithTokenAsync($"/api/users?search={prefix}", tokens.AccessToken);
        var row = Assert.Single((await response.ReadJsonAsync()).GetProperty("items").EnumerateArray());

        // Ordenados por nombre, para que dos cargas de la misma página no los muestren distinto.
        Assert.Equal([SystemRoles.Admin, SystemRoles.User], Strings(row, "roles"));
    }

    [Fact]
    public async Task Filter_counts_return_ordered_roles_and_date_windows_in_one_role_query_without_reading_users()
    {
        _ = await CreateCountsCohortAsync();
        // La base es compartida y otros tests dejan roles que PostgreSQL y .NET ordenan distinto («-a_b» y «-axb»): el
        // orden se mira entre roles propios, sin usuarios y creados desordenados.
        var prefix = "rolfiltro-" + Guid.NewGuid().ToString("N")[..8];
        string[] ownRoles = [prefix + "-a", prefix + "-b", prefix + "-c"];
        await factory.InTransactionAsync(async services =>
        {
            var repository = services.GetRequiredService<IRoleRepository>();
            foreach (var role in new[] { ownRoles[2], ownRoles[0], ownRoles[1] })
            {
                await repository.CreateAsync(role, description: null, [], Ct);
            }
        });

        await factory.ExecuteScopeAsync(async services =>
        {
            using var querySql = factory.CaptureSqlCommands();
            var result = await services.GetRequiredService<ArquitecturaBase.Application.Interfaces.Services.IUserQueryService>()
                .GetUserFilterOptionsAsync(Ct);

            Assert.True(result.IsSuccess);
            var singleCommand = Assert.Single(querySql.Commands);
            Assert.Contains("\"AspNetRoles\"", singleCommand.CommandText, StringComparison.Ordinal);
            querySql.AssertDoesNotTouchTable("AspNetUsers");
        });

        var adminId = await RequestSessions.SignInSeedAdminAsync(factory);
        using var client = factory.CreateClient();

        using var httpSql = factory.CaptureSqlCommands();
        using var response = await client.SendAsync(
            HttpMethod.Get,
            "/api/users/filter-counts",
            userId: adminId.ToString("D", System.Globalization.CultureInfo.InvariantCulture));
        var options = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var permissionQuery = Assert.Single(httpSql.Commands,
            command => command.CommandText.Contains("\"AspNetUsers\"", StringComparison.Ordinal));
        Assert.Contains("FROM \"AspNetRoleClaims\"", permissionQuery.CommandText, StringComparison.Ordinal);
        Assert.Single(httpSql.Commands, command => command.CommandText.Contains("\"AspNetRoles\"", StringComparison.Ordinal));
        Assert.False(options.TryGetProperty("status", out _));
        var roles = Strings(options, "roles");
        Assert.Equal(ownRoles, roles.Where(role => role.StartsWith(prefix, StringComparison.Ordinal)));
        Assert.Contains(SystemRoles.Admin, roles);
        Assert.Contains(SystemRoles.User, roles);
        Assert.Equal(
            [7, 30],
            options.GetProperty("createdWithin").EnumerateArray().Select(item => item.GetInt32()));
    }

    [Fact]
    public async Task Listing_users_sorted_by_creation_date_uses_partial_indexes_without_sequential_scans()
    {
        var seededIds = new List<Guid>(400);
        var baseTime = factory.Clock.GetUtcNow().UtcDateTime;

        await factory.ExecuteDbContextAsync(async db =>
        {
            for (var index = 0; index < 400; index++)
            {
                var user = ArquitecturaBase.Infrastructure.Identity.ApplicationUser.Create(
                    $"ec2-idx-{Guid.NewGuid():N}@example.com",
                    emailConfirmed: true,
                    phoneNumber: null,
                    phoneNumberConfirmed: false,
                    displayName: $"Cuenta {index}",
                    culture: "es");
                user.SetActive(index % 4 != 0);
                db.Users.Add(user);
                seededIds.Add(user.Id);
            }

            await db.SaveChangesAsync(Ct);
            _ = baseTime;
        });

        try
        {
            var adminId = await RequestSessions.SignInSeedAdminAsync(factory);
            using var client = factory.CreateClient();

            foreach (var url in new[]
            {
                "/api/users?page=1&pageSize=20&sort=-createdAtUtc",
                "/api/users?page=1&pageSize=20&sort=-createdAtUtc&isActive=true",
            })
            {
                CapturedSqlCommand pageCommand;
                using (var sql = factory.CaptureSqlCommands())
                {
                    using var response = await client.SendAsync(
                        HttpMethod.Get,
                        url,
                        userId: adminId.ToString("D", System.Globalization.CultureInfo.InvariantCulture));
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);

                    pageCommand = Assert.Single(
                        sql.Commands,
                        command => command.CommandText.Contains("\"AspNetUsers\"", StringComparison.Ordinal)
                            && command.CommandText.Contains("LIMIT", StringComparison.Ordinal));
                }

                await factory.ExecuteDbContextAsync(db =>
                    ExplainPlanAssert.AssertNoSeqScanAsync(db, pageCommand, "AspNetUsers", Ct));
            }
        }
        finally
        {
            await factory.ExecuteDbContextAsync(db =>
                db.Users.IgnoreQueryFilters().Where(user => seededIds.Contains(user.Id)).ExecuteDeleteAsync(Ct));
        }
    }

    [Fact]
    public async Task Filter_counts_require_the_users_read_permission()
    {
        using var client = factory.CreateClient();
        var tokens = await client.LoginAsync(factory, TestEmails.Unique("nocounts"));

        using var response = await client.GetWithTokenAsync("/api/users/filter-counts", tokens.AccessToken);
        var problem = await response.ReadJsonAsync();

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("Http.Forbidden", problem.GetProperty("code").GetString());
    }

    /// <summary>Dos usuarios con el rol Admin y ninguno con User: uno activo y el otro no.</summary>
    private async Task<string> CreateCountsCohortAsync()
    {
        var prefix = TestEmails.Unique("counts").Split('@')[0];
        await factory.InTransactionAsync(async services =>
        {
            var users = services.GetRequiredService<IUserRepository>();
            var on = await users.CreateAsync(Email.Create(prefix + "-on@example.com").Value, "Activa", "es", Ct);
            await users.SetRolesAsync(on.Id, [SystemRoles.Admin], Ct);
            var off = await users.CreateAsync(Email.Create(prefix + "-off@example.com").Value, "Apagado", "es", Ct);
            await users.SetRolesAsync(off.Id, [SystemRoles.Admin], Ct);
            await users.SetActiveAsync(off.Id, isActive: false, Ct);
        });

        return prefix;
    }

    private static string[] Emails(JsonElement page) =>
        page.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("email").GetString()!).ToArray();

    private static string[] Strings(JsonElement element, string property) =>
        element.GetProperty(property).EnumerateArray().Select(item => item.GetString()!).ToArray();
}
