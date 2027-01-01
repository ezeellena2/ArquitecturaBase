using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.WhatsApp;

/// <summary>The support owner as WhatsApp sees it: not installed until a test turns it on, and only for the accounts it names.</summary>
internal sealed class FakeSupportRequestChannel : ISupportRequestChannel
{
    public static readonly AssistantCapabilityReference Capability = new("support.propose-request", 2);

    public bool Installed { get; set; }
    public HashSet<Guid> Requesters { get; } = [];

    public Task<SupportRequestAccess> FindAccessAsync(Guid requesterUserId, CancellationToken cancellationToken) => Task.FromResult(Installed
        ? new SupportRequestAccess(SupportRequestChannelAvailability.Available, Requesters.Contains(requesterUserId), Capability, new(5, 5 * 1024 * 1024, 120, 4000))
        : SupportRequestAccess.NotInstalled);

    public Task<Result<SupportRequestCreatedResponse>> CreateAsync(SupportRequestCreationRequest request, CancellationToken cancellationToken) =>
        throw new NotSupportedException("Only the button creates a support request.");
}
