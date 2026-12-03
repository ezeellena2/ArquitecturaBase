using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// Neutral port for creating support requests from an optional channel without either module naming the other. The core registers
/// the unavailable version («not installed») and the optional support module replaces it.
/// </summary>
public interface ISupportRequestChannel
{
    /// <summary>
    /// Whether support requests are installed and enabled, whether the named account can request support (never the current session),
    /// the capability that proposes a request and the request limits.
    /// </summary>
    Task<SupportRequestAccess> FindAccessAsync(Guid personUserId, CancellationToken cancellationToken);

    /// <summary>
    /// Creates a support request for the named account once per proposal, returning the request id and the ticket key when available.
    /// </summary>
    Task<Result<SupportRequestCreatedResponse>> CreateAsync(SupportRequestCreationRequest request, CancellationToken cancellationToken);
}
