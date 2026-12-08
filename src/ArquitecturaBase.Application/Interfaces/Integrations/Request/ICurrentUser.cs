namespace ArquitecturaBase.Application.Interfaces.Integrations.Request;

/// <summary>Usuario de la petición actual. Sin sesión, <see cref="UserId"/> es null.</summary>
public interface ICurrentUser
{
    Guid? UserId { get; }

    bool IsAuthenticated { get; }

    /// <summary>Vencimiento del token de acceso de la petición (<c>exp</c>), o null cuando la sesión no lleva vencimiento en claims.</summary>
    DateTimeOffset? SessionExpiresAtUtc => null;
}
