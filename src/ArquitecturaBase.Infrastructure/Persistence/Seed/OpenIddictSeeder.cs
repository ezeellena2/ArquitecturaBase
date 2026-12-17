using ArquitecturaBase.Application.Models.Auth;
using ArquitecturaBase.Infrastructure.Identity.OpenIddict;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ArquitecturaBase.Infrastructure.Persistence.Seed;

/// <summary>El scope "api" y el cliente público "web" con PKCE. Si ya existen, los actualiza con la configuración actual.</summary>
internal sealed class OpenIddictSeeder(
    IOpenIddictApplicationManager applicationManager,
    IOpenIddictScopeManager scopeManager,
    IOptions<WebClientOptions> webClientOptions,
    IEnumerable<DelegatedClient> delegatedClients)
{
    public async Task SeedAsync(CancellationToken cancellationToken)
    {
        await SeedScopeAsync(AuthServerDefaults.ApiScope, "ArquitecturaBase API", AuthServerDefaults.ApiResource, cancellationToken);
        await SeedWebClientAsync(cancellationToken);
        foreach (var client in delegatedClients)
        {
            await SeedScopeAsync(client.Scope, client.Resource, client.Audience.AbsoluteUri, cancellationToken);
            var descriptor = new OpenIddictApplicationDescriptor
            {
                ClientId = client.ClientId,
                ClientType = ClientTypes.Public,
                ConsentType = ConsentTypes.Explicit,
                DisplayName = client.Name,
                RedirectUris = { client.RedirectUri },
                Requirements = { Requirements.Features.ProofKeyForCodeExchange },
                Permissions =
                {
                    Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.Revocation,
                    Permissions.GrantTypes.AuthorizationCode, Permissions.GrantTypes.RefreshToken,
                    Permissions.ResponseTypes.Code, Permissions.Prefixes.Scope + client.Scope,
                    Permissions.Prefixes.Resource + client.Audience.AbsoluteUri,
                },
            };
            await SaveClientAsync(descriptor, cancellationToken);
        }
    }

    private async Task SeedScopeAsync(string name, string displayName, string resource, CancellationToken cancellationToken)
    {
        var descriptor = new OpenIddictScopeDescriptor
        {
            Name = name,
            DisplayName = displayName,
        };
        descriptor.Resources.Add(resource);

        var scope = await scopeManager.FindByNameAsync(name, cancellationToken);

        if (scope is null)
        {
            await scopeManager.CreateAsync(descriptor, cancellationToken);
        }
        else
        {
            await scopeManager.UpdateAsync(scope, descriptor, cancellationToken);
        }
    }

    private async Task SeedWebClientAsync(CancellationToken cancellationToken)
    {
        var descriptor = new OpenIddictApplicationDescriptor
        {
            ClientId = AuthServerDefaults.WebClientId,
            ClientType = ClientTypes.Public,
            ConsentType = ConsentTypes.Implicit,
            DisplayName = "ArquitecturaBase Web",
        };

        descriptor.Permissions.UnionWith(
        [
            Permissions.Endpoints.Authorization,
            Permissions.Endpoints.Token,
            Permissions.Endpoints.EndSession,
            Permissions.Endpoints.Revocation,
            Permissions.GrantTypes.AuthorizationCode,
            Permissions.GrantTypes.RefreshToken,
            Permissions.ResponseTypes.Code,
            Permissions.Scopes.Email,
            Permissions.Scopes.Profile,
            Permissions.Scopes.Roles,
            Permissions.Prefixes.Scope + AuthServerDefaults.ApiScope,
        ]);
        descriptor.Requirements.Add(Requirements.Features.ProofKeyForCodeExchange);
        descriptor.RedirectUris.UnionWith(webClientOptions.Value.RedirectUris);
        descriptor.PostLogoutRedirectUris.UnionWith(webClientOptions.Value.PostLogoutRedirectUris);

        await SaveClientAsync(descriptor, cancellationToken);
    }

    private async Task SaveClientAsync(OpenIddictApplicationDescriptor descriptor, CancellationToken cancellationToken)
    {
        var client = await applicationManager.FindByClientIdAsync(descriptor.ClientId!, cancellationToken);

        if (client is null)
        {
            await applicationManager.CreateAsync(descriptor, cancellationToken);
        }
        else
        {
            await applicationManager.UpdateAsync(client, descriptor, cancellationToken);
        }
    }
}
