using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;

internal sealed class AiBusinessInformationChangeRecorder(IAiBusinessInformationFingerprint fingerprint, TimeProvider timeProvider)
{
    public bool Matches(UpdateAiBusinessInformationRequest request, AiBusinessInformationChange change) =>
        fingerprint.Matches(request, change.KeyId, change.Fingerprint);

    public AiBusinessInformationChange Create(UpdateAiBusinessInformationRequest request, Guid operatorId, long revision) =>
        AiBusinessInformationChange.Create(request.RequestId, operatorId, fingerprint.Create(request, fingerprint.ActiveKeyId),
            fingerprint.ActiveKeyId, revision, timeProvider.GetUtcNow().UtcDateTime);
}
