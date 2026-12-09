using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Application.Models.Roles;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Persistence;

[Collection(ApiTestGroup.Name)]
public sealed class RoleRepositoryTransactionTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Failed_claim_write_rolls_back_role_and_preceding_claim_writes()
    {
        var oldName = UniqueName();
        var newName = UniqueName();
        var roleId = await factory.InTransactionAsync(services => services.GetRequiredService<IRoleRepository>()
            .CreateAsync(oldName, "Before", [Permissions.Users.Read], Ct));

        // El nombre, la descripción y dos cambios de claims se autoguardan antes de llegar al valor nulo.
        // El valor nulo provoca un error determinista al construir el último Claim.
        await Assert.ThrowsAsync<ArgumentNullException>(() => factory.ExecuteScopeAsync(services =>
            services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(
                async ct =>
                {
                    await services.GetRequiredService<IRoleRepository>().UpdateAsync(
                        roleId, newName, "After", [Permissions.Roles.Read, null!], ct);

                    return Result.Success();
                },
                CommitPolicy.OnSuccess,
                Ct)));

        var persisted = await factory.ExecuteScopeAsync(async services =>
        {
            var reader = services.GetRequiredService<IRoleReader>();
            return (
                Role: await reader.FindByIdAsync(roleId, Ct),
                NewNameExists: await reader.ExistsByNameAsync(newName, excludedRoleId: null, Ct));
        });

        Assert.NotNull(persisted.Role);
        Assert.Equal(oldName, persisted.Role.Name);
        Assert.Equal("Before", persisted.Role.Description);
        Assert.Equal([Permissions.Users.Read], persisted.Role.Permissions);
        Assert.False(persisted.NewNameExists);
    }

    /// <summary>
    /// Cada escritura de roles exige la transacción del caso de uso y, sin ella, lanza antes de tocar nada. El mensaje
    /// distingue esa guarda de los otros InvalidOperationException del repositorio (un rol que no existe, un rechazo de
    /// Identity).
    /// </summary>
    [Theory]
    [InlineData(nameof(IRoleRepository.CreateAsync))]
    [InlineData(nameof(IRoleRepository.UpdateAsync))]
    [InlineData(nameof(IRoleRepository.DeleteAsync))]
    public async Task Role_writes_outside_a_transaction_throw_and_change_nothing(string write)
    {
        var name = UniqueName();
        var other = UniqueName();
        var roleId = await factory.InTransactionAsync(services => services.GetRequiredService<IRoleRepository>()
            .CreateAsync(name, "Before", [Permissions.Users.Read], Ct));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => factory.ExecuteScopeAsync(async services =>
        {
            var roles = services.GetRequiredService<IRoleRepository>();
            await (write switch
            {
                nameof(IRoleRepository.CreateAsync) =>
                    (Task)roles.CreateAsync(other, null, [Permissions.Users.Read], Ct),
                nameof(IRoleRepository.UpdateAsync) =>
                    roles.UpdateAsync(roleId, other, "After", [Permissions.Roles.Read], Ct),
                nameof(IRoleRepository.DeleteAsync) => roles.DeleteAsync(roleId, Ct),
                _ => throw new ArgumentOutOfRangeException(nameof(write), write, "Unknown role write."),
            });
        }));

        Assert.Contains(nameof(IUnitOfWork.ExecuteInTransactionAsync), error.Message, StringComparison.Ordinal);
        var persisted = await factory.ExecuteScopeAsync(async services =>
        {
            var reader = services.GetRequiredService<IRoleReader>();
            return (
                Role: await reader.FindByIdAsync(roleId, Ct),
                OtherExists: await reader.ExistsByNameAsync(other, excludedRoleId: null, Ct));
        });
        Assert.NotNull(persisted.Role);
        Assert.Equal(name, persisted.Role.Name);
        Assert.Equal("Before", persisted.Role.Description);
        Assert.Equal([Permissions.Users.Read], persisted.Role.Permissions);
        Assert.False(persisted.OtherExists);
    }

    [Fact]
    public async Task Service_creates_updates_and_deletes_a_role_through_the_repository()
    {
        var name = UniqueName();
        var renamed = UniqueName();

        // Como el administrador: el servicio sólo deja dar los permisos que tiene quien pide.
        var adminId = await RequestSessions.SignInSeedAdminAsync(factory);
        var created = await factory.ExecuteScopeAsync(services =>
        {
            services.ActAs(adminId);
            return services.GetRequiredService<IRoleService>()
                .CreateAsync(new CreateRoleRequest($"  {name}  ", "Before", [Permissions.Users.Read]), Ct);
        });
        Assert.True(created.IsSuccess);

        var updated = await factory.ExecuteScopeAsync(services =>
        {
            services.ActAs(adminId);
            return services.GetRequiredService<IRoleService>()
                .UpdateAsync(new UpdateRoleRequest(created.Value, renamed, "After", [Permissions.Roles.Read], 1), Ct);
        });
        Assert.True(updated.IsSuccess);

        var changed = await factory.ExecuteScopeAsync(services => services.GetRequiredService<IRoleReader>()
            .FindByIdAsync(created.Value, Ct));
        Assert.NotNull(changed);
        Assert.Equal(renamed, changed.Name);
        Assert.Equal("After", changed.Description);
        Assert.Equal([Permissions.Roles.Read], changed.Permissions);

        var deleted = await factory.ExecuteScopeAsync(services => services.GetRequiredService<IRoleService>()
            .DeleteAsync(new DeleteRoleRequest(created.Value), Ct));
        Assert.True(deleted.IsSuccess);

        var missing = await factory.ExecuteScopeAsync(services => services.GetRequiredService<IRoleReader>()
            .FindByIdAsync(created.Value, Ct));
        Assert.Null(missing);
    }

    [Fact]
    public async Task Updating_35_role_permissions_and_unchanged_user_display_name_execute_zero_savepoints_and_skip_noop_update()
    {
        var roleName = UniqueName();
        var renamed = UniqueName();
        var roleId = await factory.InTransactionAsync(services => services.GetRequiredService<IRoleRepository>()
            .CreateAsync(roleName, "Inicial", [Permissions.Users.Read], Ct));
        var targetPermissions = Enumerable.Range(1, 35)
            .Select(index => $"area.permission_{index:D2}")
            .Order(StringComparer.Ordinal)
            .ToArray();

        await factory.ExecuteScopeAsync(async services =>
        {
            using var sql = factory.CaptureSqlCommands();
            await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async innerCt =>
            {
                await services.GetRequiredService<IRoleRepository>()
                    .UpdateAsync(roleId, renamed, "En lote", targetPermissions, innerCt);
                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct);

            sql.AssertNoSavepoints();
            sql.AssertMaxCommands(3);
        });

        var persistedRole = await factory.ExecuteScopeAsync(services =>
            services.GetRequiredService<IRoleReader>().FindByIdAsync(roleId, Ct));
        Assert.NotNull(persistedRole);
        Assert.Equal(renamed, persistedRole.Name);
        Assert.Equal("En lote", persistedRole.Description);
        Assert.Equal(2, persistedRole.Revision);
        Assert.Equal(targetPermissions, persistedRole.Permissions);

        var user = await factory.InTransactionAsync(services => services.GetRequiredService<IUserRepository>()
            .CreateAsync(ArquitecturaBase.Domain.ValueObjects.Email.Create(TestEmails.Unique("noop-name")).Value, "Mismo Nombre", "es", Ct));

        await factory.ExecuteScopeAsync(async services =>
        {
            using var sql = factory.CaptureSqlCommands();
            await services.GetRequiredService<IUnitOfWork>().ExecuteInTransactionAsync(async innerCt =>
            {
                await services.GetRequiredService<IUserRepository>()
                    .SetDisplayNameAsync(user.Id, "Mismo Nombre", innerCt);
                return Result.Success();
            }, CommitPolicy.OnSuccess, Ct);

            sql.AssertNoSavepoints();
            Assert.DoesNotContain(
                sql.Commands,
                command => command.CommandText.Contains("UPDATE", StringComparison.OrdinalIgnoreCase));
        });

        var persistedUser = await factory.ExecuteScopeAsync(services =>
            services.GetRequiredService<IUserReader>().FindByIdAsync(user.Id, Ct));
        Assert.NotNull(persistedUser);
        Assert.Equal("Mismo Nombre", persistedUser.DisplayName);
        Assert.Equal(user.Revision, persistedUser.Revision);
    }

    private static string UniqueName() => "rol-" + Guid.NewGuid().ToString("N")[..8];
}
