using System.Globalization;
using ArquitecturaBase.Application.Interfaces.Integrations.Emails;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Auth;
using ArquitecturaBase.Domain.Authentication;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;

namespace ArquitecturaBase.Application.Services.Auth;

/// <summary>
/// El pedido de un código para entrar por correo, ya validado: emite el código con <see cref="LoginCodeIssuer"/> y se lo
/// manda a la cuenta o a quien todavía puede crear una. Corre dentro del límite de <see cref="LoginCodeService"/>: no
/// guarda, y lo que encola queda marcado en la fila antes del commit. Antes de emitir mira los topes diarios del correo
/// (N7, <see cref="EmailQuotaGuard"/>): el de la dirección y el de todos, que responden igual tenga o no cuenta el correo.
/// El pedido por un número lo da el módulo del canal (con WhatsApp, su módulo), con el mismo emisor.
/// </summary>
internal sealed class SignInCodeIssuer(
    LoginCodeIssuer issuer,
    EmailQuotaGuard emailQuota,
    IUserReader users,
    IEmailTemplateRenderer templateRenderer,
    IEmailQueue emailQueue,
    AccountCreationPolicy accountCreation)
{
    // El pedido por correo, ya validado: corre dentro del límite de LoginCodeService.RequestLoginCodeAsync.
    public async Task<Result<RequestLoginCodeResponse>> RequestLoginCodeCoreAsync(
        RequestLoginCodeRequest request, CancellationToken cancellationToken)
    {
        var emailResult = Email.Create(request.Email);
        if (emailResult.IsFailure)
        {
            return emailResult.Error;
        }

        var email = emailResult.Value;
        var user = await users.FindByEmailAsync(email, cancellationToken);
        if (user is { IsActive: false })
        {
            return AccountErrors.Disabled;
        }

        var canCreateAccount = user is null && await accountCreation.AllowsNewAccountAsync(email, cancellationToken);
        // Una cuenta borrada tampoco puede entrar: donde se le mandaría un código como a quien puede crear una, se avisa (AB-395).
        // Donde no, sigue siendo un destino sin cuenta más y no se dice nada.
        if (canCreateAccount && await users.ExistsDeletedByEmailAsync(email, cancellationToken))
        {
            return AccountErrors.Disabled;
        }

        // N7: se mira con cualquier destino, antes de saber si el código sale; el de la dirección cuenta también los que no
        // salen (un correo sin cuenta en InviteOnly), así ningún tope dice qué correos tienen cuenta.
        if (await emailQuota.CheckCodeAsync(requestedByUserId: null, cancellationToken) is { } quotaError)
        {
            return quotaError;
        }

        var issued = await issuer.IssueSignInCodeAsync(LoginCodeDestination.ForEmail(email), cancellationToken);
        if (issued.IsFailure)
        {
            return issued.Error;
        }

        // La fila también se guarda para un correo desconocido en InviteOnly: los límites no pueden revelar
        // si existe la cuenta. El administrador inicial puede recibir el email antes de crear su cuenta.
        if (user is not null || canCreateAccount)
        {
            var culture = user is null ? CultureInfo.CurrentUICulture : CultureInfo.GetCultureInfo(user.Culture);

            // Se encola antes del commit para que la fila se confirme ya marcada como enviada. Encolar no espera al
            // SMTP, así que no alarga el lock del destino. Si la cola está llena, el código se guarda como no enviado.
            var message = await templateRenderer.RenderLoginCodeAsync(email.Value, issued.Value.Code, issued.Value.LifetimeMinutes, culture,
                cancellationToken);
            if (await emailQueue.TryEnqueueAsync(message with { ExpiresAtUtc = issued.Value.SendBeforeUtc }, cancellationToken))
            {
                issued.Value.LoginCode.MarkSent(issued.Value.IssuedAtUtc);
            }
        }

        return new RequestLoginCodeResponse(issued.Value.ResendCooldownSeconds);
    }
}
