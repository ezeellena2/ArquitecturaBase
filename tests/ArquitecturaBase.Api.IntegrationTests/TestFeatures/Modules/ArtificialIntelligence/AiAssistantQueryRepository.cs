using ArquitecturaBase.Application.Interfaces.Integrations.Messaging;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Configuration;
using ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Persistence.Repositories;
using ArquitecturaBase.Infrastructure.Persistence;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.ArtificialIntelligence;

/// <summary>
/// The assistant's repository for a test that only reads or composes its queries: nothing is added there, so its outbox refuses.
/// </summary>
internal static class AiAssistantQueryRepository
{
    public static AiAssistantRepository Create(ApplicationDbContext db, TimeProvider clock) =>
        new(db, clock, new RefusingOutbox(), new AiAssistantLimits());

    private sealed class RefusingOutbox : IMessageOutbox
    {
        public void Publish<TMessage>(TMessage message)
            where TMessage : class => throw new InvalidOperationException("A query test publishes nothing.");

        public void Schedule<TMessage>(TMessage message, DateTimeOffset at)
            where TMessage : class => throw new InvalidOperationException("A query test schedules nothing.");
    }
}
