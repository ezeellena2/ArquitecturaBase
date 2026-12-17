using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Security;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Auth;
using ArquitecturaBase.Application.Models.Identity;
using ArquitecturaBase.Domain.Authentication;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Domain.ValueObjects;

namespace ArquitecturaBase.Application.Services.Auth;

/// <summary>
/// Verifica el código que llegó por correo o por WhatsApp y devuelve el Id de la cuenta que entra: la cookie la
/// escribe <see cref="LoginCodeService"/>, después del commit. Los dos canales recorren el mismo camino (sección 10 del spec del
/// ingreso con WhatsApp); lo que cambia entre uno y otro lo sabe <see cref="SignInIdentifier"/>.
/// </summary>
internal sealed class LoginCodeVerifier(
    ILoginCodeRepository loginCodes,
    LoginAuditRecorder audits,
    IUserReader users,
    IUserRepository userRepository,
    ISignInService signIn,
    ILoginCodeHasher codeHasher,
    AccountCreationPolicy accountCreation,
    TimeProvider timeProvider)
{
    public async Task<Result<Guid>> VerifyAsync(VerifyLoginCodeRequest request, CancellationToken cancellationToken)
    {
        var identifierResult = SignInIdentifier.From(request, users, userRepository);

        if (identifierResult.IsFailure)
        {
            return identifierResult.Error;
        }

        var identifier = identifierResult.Value;

        // Los límites de la sección 5.3 se aplican de a un request por destino.
        await loginCodes.LockDestinationAsync(identifier.Destination, cancellationToken);

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var user = await identifier.FindAccountAsync(cancellationToken);

        // La fila de la cuenta, después del login-code: (el orden de backend.md) y antes de escribirla: los intentos, la
        // confirmación del destino. Una edición de la administración o del perfil en curso termina antes, y este guardado
        // no choca con su ConcurrencyStamp (un 500). Se vuelve a leer con la fila tomada: la edición pudo cambiarla (N2).
        if (user is not null)
        {
            await userRepository.LockAsync(user.Id, cancellationToken);
            user = await identifier.FindAccountAsync(cancellationToken);
        }

        // Sin un código de ingreso para ese destino, el error es el mismo que el de un código incorrecto. Uno pedido
        // desde el perfil para vincular el correo o el número no sirve para entrar.
        var loginCode = await loginCodes.GetLatestAsync(
            identifier.Destination, LoginCodePurpose.SignIn, requestedByUserId: null, cancellationToken);
        var codeWasActive = loginCode?.IsActive(nowUtc) == true;
        var verification = loginCode?.Verify(
                codeHasher.Hash(identifier.Destination, LoginCodePurpose.SignIn, request.Code!), nowUtc)
            ?? Result.Failure(LoginCodeErrors.Invalid(attemptsLeft: null));

        if (verification.IsFailure)
        {
            // Sólo suma al bloqueo un código equivocado contra uno activo (N3): sin código, o contra uno usado, vencido o
            // agotado, nadie gasta intentos de la cuenta de otro sin haber pedido un código. También suma con la cuenta
            // ya bloqueada, así quien sigue probando la mantiene bloqueada.
            if (user is not null && codeWasActive)
            {
                await signIn.RegisterFailedAttemptAsync(user.Id, cancellationToken);
            }

            return Fail(identifier, user, verification.Error);
        }

        // El bloqueo se dice recién ahora, con el código correcto, como la cuenta desactivada (N3): antes, la respuesta
        // revelaría que la cuenta existe. Un código correcto no la desbloquea: queda gastado y no abre la sesión.
        if (user is not null && await signIn.IsLockedOutAsync(user.Id, cancellationToken))
        {
            return Fail(identifier, user, AccountErrors.LockedOut);
        }

        // De acá en adelante un rechazo puede decir si la cuenta existe: la persona ya probó con el código que el destino
        // es suyo. Un código equivocado no lo dice; el pedido de código, sólo para una cuenta desactivada (O11).
        if (ReturnUrls.IsDelegated(request.ReturnUrl) &&
            (request.Register == true || user is null ||
                !(request.IsByPhone ? user.PhoneNumberConfirmed : user.EmailConfirmed)))
        {
            return Fail(identifier, user, AccountErrors.NotRegistered);
        }

        if (request.Register == false && user is null && !accountCreation.IsInitialAdmin(identifier.Email))
        {
            return Fail(identifier, user, AccountErrors.NotRegistered);
        }

        if (request.Register == true && user is not null)
        {
            return Fail(identifier, user, user.IsActive ? AccountErrors.AlreadyRegistered : AccountErrors.Disabled);
        }

        if (user is null)
        {
            var created = await CreateAccountAsync(identifier, request.Register == true ? request.DisplayName?.Trim() : null, cancellationToken);

            if (created.IsFailure)
            {
                return Fail(identifier, user: null, created.Error);
            }

            user = created.Value;
        }
        else
        {
            await identifier.ConfirmAsync(user, cancellationToken);
        }

        // Se informa recién ahora: el usuario ya probó que el correo o el número es suyo.
        if (!user.IsActive)
        {
            return Fail(identifier, user, AccountErrors.Disabled);
        }

        await signIn.ResetFailedAttemptsAsync(user.Id, cancellationToken);

        audits.Succeeded(identifier.Destination.Value, user.Id, identifier.Method);

        return user.Id;
    }

    /// <summary>
    /// La cuenta de quien acaba de probar con el código que el correo o el número es suyo y todavía no tiene una. Como
    /// el código ya se verificó, los rechazos se pueden decir con todas las letras, igual que con Google y en el mismo
    /// orden: primero si el registro permite crearla y después la cuenta borrada.
    /// </summary>
    private async Task<Result<UserAccount>> CreateAccountAsync(SignInIdentifier identifier, string? displayName, CancellationToken cancellationToken)
    {
        // En Open, cualquiera; en InviteOnly, solo el administrador inicial (AccountCreationPolicy). Se mira acá y no
        // solo en el pedido: InviteOnly se sostenía solo porque el pedido no le manda el código a un destino sin
        // cuenta, y con dos canales esa defensa no alcanza (hallazgo 1 de la etapa 1, sección 10 del spec del ingreso
        // con WhatsApp).
        if (!await accountCreation.AllowsNewAccountAsync(identifier.Email, cancellationToken))
        {
            return AccountErrors.NotInvited;
        }

        // Una cuenta borrada no aparece en ninguna búsqueda, así que sin esto se intentaría crear otra con el mismo
        // correo o número y el índice único la rechazaría con un 500. Se informa como cuenta deshabilitada, que es lo
        // que es.
        if (await identifier.BelongsToDeletedAccountAsync(cancellationToken))
        {
            return AccountErrors.Disabled;
        }

        var preferences = await accountCreation.GetPreferencesAsync(fromCurrentRequest: true, cancellationToken);
        return await identifier.CreateAccountAsync(displayName, preferences.DefaultCulture, preferences.DefaultTimeZoneId, cancellationToken);
    }

    private Error Fail(SignInIdentifier identifier, UserAccount? user, Error error) =>
        audits.Failed(identifier.Destination.Value, user?.Id, identifier.Method, error);

    /// <summary>
    /// Con qué se presenta la persona: el correo o el número. Cada uno sabe su destino (el del lock, el código y la
    /// auditoría), su método de ingreso, cómo se busca su cuenta, cómo se reconoce una cuenta borrada y cómo se crea
    /// una. El resto del ingreso es el mismo para los dos.
    /// </summary>
    private abstract class SignInIdentifier(LoginCodeDestination destination, LoginMethod method)
    {
        /// <summary>El correo normalizado o el número en formato internacional: lo que queda en la auditoría.</summary>
        public LoginCodeDestination Destination { get; } = destination;

        public LoginMethod Method { get; } = method;

        /// <summary>
        /// El correo con el que se crearía la cuenta, o null si la persona se presenta con el número. Es lo que mira
        /// <see cref="AccountCreationPolicy"/> para reconocer al administrador inicial.
        /// </summary>
        public abstract Email? Email { get; }

        /// <summary>Con el número si vino (el validador ya controló que venga uno solo); si no, con el correo.</summary>
        public static Result<SignInIdentifier> From(
            VerifyLoginCodeRequest request, IUserReader reader, IUserRepository repository)
        {
            if (request.IsByPhone)
            {
                var phone = PhoneNumber.Create(request.Phone);

                return phone.IsSuccess ? new PhoneIdentifier(phone.Value, reader, repository) : phone.Error;
            }

            var email = Email.Create(request.Email);

            return email.IsSuccess ? new EmailIdentifier(email.Value, reader, repository) : email.Error;
        }

        public abstract Task<UserAccount?> FindAccountAsync(CancellationToken cancellationToken);

        public abstract Task<bool> BelongsToDeletedAccountAsync(CancellationToken cancellationToken);

        public abstract Task<UserAccount> CreateAccountAsync(string? displayName, string culture, string timeZoneId, CancellationToken cancellationToken);

        /// <summary>Lo que cambia en una cuenta que ya existía, ahora que la persona probó que el destino es suyo.</summary>
        public virtual Task ConfirmAsync(UserAccount user, CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>
    /// El correo: el alta lo deja verificado, y el que cargó un administrador queda verificado cuando la persona entra con
    /// él (sección 6.1 del spec del ingreso con WhatsApp), como el número.
    /// </summary>
    private sealed class EmailIdentifier(Email email, IUserReader reader, IUserRepository repository)
        : SignInIdentifier(LoginCodeDestination.ForEmail(email), LoginMethod.Code)
    {
        public override Email? Email => email;

        public override Task<UserAccount?> FindAccountAsync(CancellationToken cancellationToken) =>
            reader.FindByEmailAsync(email, cancellationToken);

        public override Task<bool> BelongsToDeletedAccountAsync(CancellationToken cancellationToken) =>
            reader.ExistsDeletedByEmailAsync(email, cancellationToken);

        public override Task<UserAccount> CreateAccountAsync(string? displayName, string culture, string timeZoneId, CancellationToken cancellationToken) =>
            repository.CreateAsync(email, phone: null, phoneConfirmed: false, displayName, culture, cancellationToken, timeZoneId);

        public override Task ConfirmAsync(UserAccount user, CancellationToken cancellationToken) =>
            user.EmailConfirmed
                ? Task.CompletedTask
                : repository.SetEmailAsync(user.Id, email, confirmed: true, cancellationToken);
    }

    /// <summary>
    /// El número de WhatsApp: el alta crea una cuenta sin correo, con el número verificado, y el número que cargó un
    /// administrador queda verificado cuando la persona entra con él (sección 6.1 del spec del ingreso con WhatsApp).
    /// </summary>
    private sealed class PhoneIdentifier(PhoneNumber phone, IUserReader reader, IUserRepository repository)
        : SignInIdentifier(LoginCodeDestination.ForPhone(phone), LoginMethod.WhatsAppCode)
    {
        // Sin correo: el número nunca es el del administrador inicial, así que solo Open le crea la cuenta.
        public override Email? Email => null;

        public override Task<UserAccount?> FindAccountAsync(CancellationToken cancellationToken) =>
            reader.FindByPhoneAsync(phone, cancellationToken);

        public override Task<bool> BelongsToDeletedAccountAsync(CancellationToken cancellationToken) =>
            reader.ExistsDeletedByPhoneAsync(phone, cancellationToken);

        public override Task<UserAccount> CreateAccountAsync(string? displayName, string culture, string timeZoneId, CancellationToken cancellationToken) =>
            repository.CreateAsync(email: null, phone, phoneConfirmed: true, displayName, culture, cancellationToken, timeZoneId);

        public override Task ConfirmAsync(UserAccount user, CancellationToken cancellationToken) =>
            user.PhoneNumberConfirmed
                ? Task.CompletedTask
                : repository.SetPhoneAsync(user.Id, phone, confirmed: true, cancellationToken);
    }
}
