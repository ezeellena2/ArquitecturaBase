using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Persistence;

namespace ArquitecturaBase.Application.Services.Users;

/// <summary>
/// Corta todo acceso ya emitido de una cuenta, dentro de la transacción del caso de uso: renueva el security stamp y revoca
/// autorizaciones y tokens de OpenIddict. Son UPDATE inmediatos: un rollback posterior también los deshace.
/// </summary>
/// <remarks>
/// Quien llama ya tomó el lock de la cuenta (<see cref="LockAsync"/>, o <see cref="PhoneNumberLinker.LockAsync"/>, que lo
/// toma después de los participantes del número). El lock es un paso aparte porque el orden global (primero los locks de los
/// participantes del número, después la cuenta) lo decide quien llama.
/// </remarks>
internal sealed class AccountAccessRevoker(ILoginLinkRepository loginLinks, ISignInService signIn)
{
    /// <summary>
    /// El lock de la cuenta (<see cref="ILoginLinkRepository.LockAccountAsync"/>), hasta el final del límite: pone en fila la
    /// revocación con los demás cambios de acceso y de número de la cuenta.
    /// </summary>
    public Task LockAsync(Guid userId, CancellationToken cancellationToken) =>
        loginLinks.LockAccountAsync(userId, cancellationToken);

    public Task RevokeAsync(Guid userId, CancellationToken cancellationToken) =>
        signIn.RevokeSessionsAsync(userId, cancellationToken);
}
