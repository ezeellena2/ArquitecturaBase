namespace ArquitecturaBase.Application.Interfaces.Integrations.Files;

/// <summary>
/// Issues a one-time upload grant (SAS) for a single server-generated key, allowing only to create (<c>c</c>) that object
/// and for at most <see cref="MaxLifetime"/> (ADR 0036, fase 3). Reading, listing and overwriting an existing object stay forbidden.
/// </summary>
public interface IPrivateFileUploadGrantIssuer
{
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(1);

    bool IsAvailable { get; }

    string? UploadOrigin { get; }

    Task<Uri> CreateUploadGrantAsync(string key, DateTime expiresAtUtc, CancellationToken cancellationToken);
}
