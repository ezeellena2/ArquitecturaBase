using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenIddict.Abstractions;
using OpenIddict.Server;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ArquitecturaBase.Infrastructure.Identity.OpenIddict;

internal static class OpenIddictRegistration
{
    public const string TestingEnvironment = "Testing";

    public const string IssuerKey = "Authentication:Issuer";

    public static IServiceCollection AddOpenIddictServer(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddOptions<WebClientOptions>()
            .BindConfiguration(WebClientOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOpenIddict()
            .AddCore(options => options
                .UseEntityFrameworkCore()
                .UseDbContext<ApplicationDbContext>()
                .ReplaceDefaultEntities<Guid>())
            .AddServer(options =>
            {
                options
                    .SetAuthorizationEndpointUris(AuthServerDefaults.AuthorizationEndpoint)
                    .SetTokenEndpointUris(AuthServerDefaults.TokenEndpoint)
                    .SetEndSessionEndpointUris(AuthServerDefaults.EndSessionEndpoint)
                    .SetUserInfoEndpointUris(AuthServerDefaults.UserInfoEndpoint)
                    .SetRevocationEndpointUris(AuthServerDefaults.RevocationEndpoint)
                    .SetIntrospectionEndpointUris(AuthServerDefaults.IntrospectionEndpoint);

                // Authorization code con PKCE obligatorio y refresh token. Client credentials queda para más adelante.
                options
                    .AllowAuthorizationCodeFlow()
                    .RequireProofKeyForCodeExchange()
                    .AllowRefreshTokenFlow();

                options.RegisterScopes(
                    Scopes.OpenId, Scopes.Profile, Scopes.Email, Scopes.Roles, Scopes.OfflineAccess, AuthServerDefaults.ApiScope);

                // El servidor ya comprobó la pertenencia del token al cliente y revocó el token presentado.
                options.AddEventHandler<OpenIddictServerEvents.HandleRevocationRequestContext>(handler =>
                    handler.SetOrder(OpenIddictServerHandlers.Revocation.RevokeToken.Descriptor.Order + 1000)
                        .UseScopedHandler<RevokeDelegatedGrant>());

                // Los defaults de OpenIddict contradicen el spec: access token de 1 h, refresh token de 14 días y 30 s
                // en los que un refresh token ya usado se acepta de nuevo. Sin ese margen, reusarlo revoca toda la cadena.
                options
                    .SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(5))
                    .SetAccessTokenLifetime(TimeSpan.FromMinutes(15))
                    .SetRefreshTokenLifetime(AuthServerDefaults.RefreshTokenLifetime)
                    .SetRefreshTokenReuseLeeway(null);

                // El issuer es el origen que ve el navegador (sección 5.1). En desarrollo, el de Vite; si no se
                // configura, OpenIddict lo deduce del request, que a través de un proxy no es el correcto.
                var issuer = configuration[IssuerKey];

                if (!string.IsNullOrWhiteSpace(issuer))
                {
                    options.SetIssuer(issuer);
                }

                AddCredentials(options, configuration, environment);

                // Passthrough: los endpoints de /connect de la Api deciden quién es el usuario y qué claims lleva.
                options.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough()
                    .EnableUserInfoEndpointPassthrough();
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();

                // Va después de UseLocalServer: así un token revocado (logout o reuso de un refresh token) deja de
                // valer en el momento, sin esperar a que venza.
                options.EnableTokenEntryValidation();
                options.UseAspNetCore();
            });

        return services;
    }

    private sealed class RevokeDelegatedGrant(IOpenIddictTokenManager tokens)
        : IOpenIddictServerHandler<OpenIddictServerEvents.HandleRevocationRequestContext>
    {
        public async ValueTask HandleAsync(OpenIddictServerEvents.HandleRevocationRequestContext context)
        {
            if (context.Request.ClientId is { } clientId && clientId != AuthServerDefaults.WebClientId &&
                context.GenericTokenPrincipal is { } principal && principal.HasPresenter(clientId) &&
                principal.GetAuthorizationId() is { Length: > 0 } authorizationId)
                await tokens.RevokeByAuthorizationIdAsync(authorizationId, context.CancellationToken);
        }
    }

    private static void AddCredentials(OpenIddictServerBuilder options, IConfiguration configuration, IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
        {
            options.AddDevelopmentEncryptionCertificate().AddDevelopmentSigningCertificate();
        }
        else if (environment.IsEnvironment(TestingEnvironment))
        {
            options.AddEphemeralEncryptionKey().AddEphemeralSigningKey();
        }
        else
        {
            options
                .AddEncryptionCertificate(CertificateLoader.Load(configuration, "Encryption"))
                .AddSigningCertificate(CertificateLoader.Load(configuration, "Signing"));
        }
    }
}
