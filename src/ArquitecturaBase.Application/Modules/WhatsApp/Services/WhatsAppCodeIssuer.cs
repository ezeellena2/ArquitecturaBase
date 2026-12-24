using ArquitecturaBase.Application.Interfaces.Integrations.Phones;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Identity;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Services.Auth;
using ArquitecturaBase.Domain.Authentication;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>
/// Los dos pedidos de un código por WhatsApp, ya validados: para entrar y para que una cuenta pruebe desde el perfil que
/// un número es suyo (sección 12 del spec del ingreso con WhatsApp). Pasa el número por el país y por el tope diario
/// (<see cref="WhatsAppCodeQuotaGuard"/>), emite el código con <see cref="LoginCodeIssuer"/>, que sigue siendo el único
/// que emite y aplica los límites por destino, y lo encola. Lo que encola queda marcado en la fila antes del commit: corre
/// dentro del límite de quien llama (<see cref="WhatsAppLoginCodeService"/> o <see cref="ProfileWhatsAppService"/>), con
/// OnSuccess, y no guarda.
/// </summary>
internal sealed class WhatsAppCodeIssuer(
    LoginCodeIssuer issuer,
    WhatsAppCodeQuotaGuard quota,
    IUserReader users,
    IPhoneNumberParser phoneNumbers,
    IWhatsAppSendQueue sendQueue,
    IWhatsAppAvailability whatsApp,
    AccountCreationPolicy accountCreation,
    IWhatsAppSettingsReader settings)
{
    /// <summary>
    /// La ruta HTTP se omite con WhatsApp apagado: llegar hasta acá es un error de programación. El punto de entrada lo
    /// llama después de validar y antes de abrir el límite: un error de configuración no abre transacción.
    /// </summary>
    public void EnsureEnabledForSignIn()
    {
        if (!whatsApp.IsEnabled)
        {
            throw new InvalidOperationException("WhatsApp is disabled (no WhatsApp:PhoneNumberId): no WhatsApp sign-in code can be requested.");
        }
    }

    /// <summary>
    /// Lo mismo para el perfil: impide emitir un código sin entrega si otro consumidor llama al servicio directamente.
    /// </summary>
    public void EnsureEnabledForLink()
    {
        if (!whatsApp.IsEnabled)
        {
            throw new InvalidOperationException("WhatsApp is disabled (no WhatsApp:PhoneNumberId): no code to link a number can be requested.");
        }
    }

    /// <summary>
    /// Un código para entrar, a la cuenta del número o a quien todavía puede crear una. La fila también se guarda para
    /// un número desconocido en InviteOnly: sostiene los mismos límites por destino y no revela si existe la cuenta.
    /// </summary>
    public async Task<Result<RequestWhatsAppLoginCodeResponse>> RequestSignInCodeAsync(
        RequestWhatsAppLoginCodeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var phoneResult = await ReadPhoneAsync(request.Country, request.Number, cancellationToken);
        if (phoneResult.IsFailure)
        {
            return phoneResult.Error;
        }

        var phone = phoneResult.Value;
        var user = await users.FindByPhoneAsync(phone, cancellationToken);
        if (user is { IsActive: false })
        {
            return AccountErrors.Disabled;
        }

        // Con el registro abierto cualquiera pide un código para cualquier número: lo que sale gasta además un lugar de la dirección.
        var registrationOpen = await accountCreation.AllowsNewAccountAsync(email: null, cancellationToken);
        // Una cuenta borrada tampoco puede entrar: donde se le mandaría un código como a quien puede crear una, se avisa (AB-395).
        // Donde no, sigue siendo un destino sin cuenta más y no se dice nada.
        if (user is null && registrationOpen && await users.ExistsDeletedByPhoneAsync(phone, cancellationToken))
        {
            return AccountErrors.Disabled;
        }

        if (await quota.CheckAsync(cancellationToken) is { } quotaError)
        {
            return quotaError;
        }

        var issued = await issuer.IssueSignInCodeAsync(LoginCodeDestination.ForPhone(phone), cancellationToken);
        if (issued.IsFailure)
        {
            return issued.Error;
        }

        // La cola puede rechazar el mensaje. En ese caso se guarda el código como no enviado.
        if ((user is not null || registrationOpen) && await SendAsync(phone, UserCultures.Of(user), issued.Value, WhatsAppAccessEventKind.SignInCode, cancellationToken)
            && registrationOpen && quota.TakeAddress() is { } addressError)
        {
            return addressError;
        }

        return new RequestWhatsAppLoginCodeResponse(issued.Value.ResendCooldownSeconds, phone.Value, phoneNumbers.Mask(phone));
    }

    /// <summary>
    /// Un código para que <paramref name="user"/> vincule el número desde el perfil. Comparte límites por destino y tope
    /// diario con los códigos de ingreso, y tiene además un tope por cuenta (H10).
    /// </summary>
    public async Task<Result<RequestPhoneLinkCodeResponse>> RequestVerificationCodeAsync(
        UserAccount user, RequestPhoneLinkCodeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(request);

        var phoneResult = await ReadPhoneAsync(request.Country, request.Number, cancellationToken);
        if (phoneResult.IsFailure)
        {
            return phoneResult.Error;
        }

        var phone = phoneResult.Value;
        if (await quota.CheckLinkAsync(user.Id, cancellationToken) is { } quotaError)
        {
            return quotaError;
        }

        var issued = await issuer.IssueVerificationCodeAsync(LoginCodeDestination.ForPhone(phone), user.Id, cancellationToken);
        if (issued.IsFailure)
        {
            return issued.Error;
        }

        // Si la cola no lo toma, queda sin fecha de envío y no consume el tope. Con el registro abierto, quien abre varias cuentas
        // para pedir desde cada perfil gasta los lugares de su dirección (H10).
        if (await SendAsync(phone, UserCultures.Of(user), issued.Value, WhatsAppAccessEventKind.VerifyPhoneCode, cancellationToken)
            && await accountCreation.AllowsNewAccountAsync(email: null, cancellationToken) && quota.TakeAddress() is { } addressError)
        {
            return addressError;
        }

        return new RequestPhoneLinkCodeResponse(issued.Value.ResendCooldownSeconds, phone.Value, phoneNumbers.Mask(phone));
    }

    /// <summary>
    /// El código que confirma, con el número verificado de <paramref name="user"/> (que quien llama ya leyó), agregar un
    /// correo desde el perfil (cada medio confirma los cambios del otro, 2026-11-16). Es de
    /// <see cref="LoginCodePurpose.ConfirmChange"/>: no sirve para vincular el número, ni el de vincular para confirmar un
    /// cambio. La plantilla de Meta es la del código, que no admite otro texto. Tiene los mismos topes que el de vincular.
    /// </summary>
    public async Task<Result<RequestPhoneConfirmationCodeResponse>> RequestConfirmationCodeAsync(
        UserAccount user, PhoneNumber phone, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentNullException.ThrowIfNull(phone);

        if (await quota.CheckLinkAsync(user.Id, cancellationToken) is { } quotaError)
        {
            return quotaError;
        }

        var issued = await issuer.IssueConfirmationCodeAsync(LoginCodeDestination.ForPhone(phone), user.Id, cancellationToken);
        if (issued.IsFailure)
        {
            return issued.Error;
        }

        if (await SendAsync(phone, UserCultures.Of(user), issued.Value, WhatsAppAccessEventKind.VerifyPhoneCode, cancellationToken)
            && await accountCreation.AllowsNewAccountAsync(email: null, cancellationToken) && quota.TakeAddress() is { } addressError)
        {
            return addressError;
        }

        return new RequestPhoneConfirmationCodeResponse(issued.Value.ResendCooldownSeconds, phoneNumbers.Mask(phone));
    }

    // El país sale del número ya interpretado, no del que eligió la persona; los países son los de Configuración › WhatsApp (RC3-A).
    private async Task<Result<PhoneNumber>> ReadPhoneAsync(string? country, string? number, CancellationToken cancellationToken)
    {
        var phoneResult = phoneNumbers.Parse(country, number);
        if (phoneResult.IsFailure)
        {
            return phoneResult;
        }

        return WhatsAppCountries.Allows((await settings.FindAsync(cancellationToken)).AllowedCountries, phoneNumbers.RegionOf(phoneResult.Value))
            ? phoneResult
            : WhatsAppErrors.CountryNotSupported;
    }

    // Se encola antes del commit para que la fila se confirme ya marcada como enviada. Encolar no espera a Meta, así que
    // no alarga el lock del número.
    private async ValueTask<bool> SendAsync(
        PhoneNumber phone,
        string culture,
        IssuedLoginCode issued,
        WhatsAppAccessEventKind eventKind,
        CancellationToken cancellationToken)
    {
        if (!await sendQueue.TryEnqueueAsync(
            new WhatsAppLoginCodeMessage(phone, culture, issued.Code, eventKind) { ExpiresAtUtc = issued.LoginCode.ExpiresAtUtc },
            cancellationToken))
        {
            return false;
        }

        issued.LoginCode.MarkSent(issued.IssuedAtUtc);
        quota.ReportSent();
        return true;
    }
}
