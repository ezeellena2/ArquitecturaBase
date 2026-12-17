using ArquitecturaBase.Application.Models.Auth;
using Microsoft.AspNetCore;
using OpenIddict.Abstractions;
using OpenIddict.Validation;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ArquitecturaBase.Api.Authentication;

public interface IDelegatedAccess
{
    Task<bool> CanAccessAsync(Guid userId, DelegatedClient client, CancellationToken cancellationToken);
}

[AttributeUsage(AttributeTargets.Method)]
internal sealed class DelegatedResourceAttribute : Attribute;

/// <summary>El mismo emisor firma tokens web y delegados. Separarlos antes de construir HttpContext.User.</summary>
internal static class DelegatedAccess
{
    // Una lectura externa puede terminar después de la desconexión. Volver a leer fuera del contexto inicial.
    public static async Task<bool> IsCurrentAsync(this HttpContext http, CancellationToken cancellationToken)
    {
        if (http.User.GetTokenId() is not { } id) return false;
        await using var scope = http.RequestServices.CreateAsyncScope();
        var tokens = scope.ServiceProvider.GetRequiredService<IOpenIddictTokenManager>();
        var token = await tokens.FindByIdAsync(id, cancellationToken);
        return token is not null && await tokens.HasStatusAsync(token, Statuses.Valid, cancellationToken) &&
            await tokens.GetExpirationDateAsync(token, cancellationToken) >
                scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow();
    }

    public static void SeparateAudiences(this IServiceCollection services)
    {
        services.AddOpenIddict().AddValidation(options =>
            options.AddEventHandler<OpenIddictValidationEvents.ProcessAuthenticationContext>(builder =>
                builder.SetOrder(int.MaxValue).UseInlineHandler(context =>
                {
                    if (context.AccessTokenPrincipal is not { } principal) return ValueTask.CompletedTask;
                    var http = context.Transaction.GetHttpRequest()?.HttpContext;
                    var delegated = http?.GetEndpoint()?.Metadata.GetMetadata<DelegatedResourceAttribute>() is not null;
                    if (delegated)
                    {
                        var client = http!.RequestServices.GetServices<DelegatedClient>()
                            .SingleOrDefault(c => c.Audience.AbsolutePath == http.Request.Path.Value);
                        if (client is null || principal.GetAudiences() is not [var audience] ||
                            audience != client.Audience.AbsoluteUri || !principal.HasScope(client.Scope) ||
                            !principal.HasPresenter(client.ClientId))
                            context.Reject(Errors.InvalidToken);
                    }
                    else if (!principal.HasPresenter(DelegatedClient.WebClientId))
                    {
                        context.Reject(Errors.InvalidToken);
                    }
                    return ValueTask.CompletedTask;
                })));
    }
}
