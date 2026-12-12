using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

// ADR 0046: the connection shows the last check of its current revision only; a change of key, model, provider or destination advances the
// revision and leaves the earlier result behind.
internal sealed class AiConnectionLastCheckPolicy(IAiConnectionCheckReader reader, TimeProvider timeProvider)
{
    public async Task<AiConnectionResponse> WithLastCheckAsync(AiConnectionResponse connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        if (connection.UnsupportedProvider || connection.Revision < 1) return connection;
        var check = await reader.FindLatestAsync(connection.Revision, cancellationToken);
        return check is null ? connection : connection with { LastCheck = check.ToResponse(timeProvider.GetUtcNow().UtcDateTime) };
    }
}
