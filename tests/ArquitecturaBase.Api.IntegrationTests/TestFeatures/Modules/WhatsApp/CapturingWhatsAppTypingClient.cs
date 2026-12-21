using System.Collections.Concurrent;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.WhatsApp;

/// <summary>AB-437: what would go to Meta to show «escribiendo…», and what Meta answers (accepted unless the test says otherwise).</summary>
internal sealed class CapturingWhatsAppTypingClient : IWhatsAppTypingClient
{
    private readonly ConcurrentQueue<string> _shown = new();

    public IReadOnlyList<string> Shown => [.. _shown];

    public WhatsAppTypingResult Result { get; set; } = new(true);

    public Task<WhatsAppTypingResult> ShowAsync(string waMessageId, CancellationToken cancellationToken)
    {
        _shown.Enqueue(waMessageId);
        return Task.FromResult(Result);
    }
}
