using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Registry;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Registry;

/// <summary>
/// Ventanas de un minuto en memoria por host. Las personas conservan sus CUIT distintas recientes. Las consultas de
/// fondo conservan sólo los timestamps de las llamadas vigentes.
/// </summary>
internal sealed class ArcaRegistryQuota(IOptions<ArcaRegistryOptions> options, TimeProvider timeProvider) : IArcaRegistryQuota
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);
    private readonly object gate = new();
    private readonly Dictionary<Guid, Dictionary<string, DateTimeOffset>> recent = [];
    private readonly Queue<DateTimeOffset> backgroundCalls = new();
    private DateTimeOffset nextPruneAt;

    public bool Admit(Guid? operatorId, string cuit)
    {
        if (operatorId is not { } id) return true;
        lock (gate)
        {
            var now = timeProvider.GetUtcNow();
            PruneOperators(now);
            if (!recent.TryGetValue(id, out var lookups))
            {
                lookups = new Dictionary<string, DateTimeOffset>(StringComparer.Ordinal);
                recent.Add(id, lookups);
            }

            foreach (var stale in lookups.Where(lookup => now - lookup.Value >= Window).Select(lookup => lookup.Key).ToArray()) lookups.Remove(stale);
            if (!lookups.ContainsKey(cuit) && lookups.Count >= options.Value.LookupsPerMinute) return false;
            lookups[cuit] = now;
            return true;
        }
    }

    public DateTime? AdmitBackgroundLookup()
    {
        lock (gate)
        {
            var now = timeProvider.GetUtcNow();
            PruneOperators(now);
            while (backgroundCalls.TryPeek(out var started) && now - started >= Window) backgroundCalls.Dequeue();
            if (backgroundCalls.Count >= options.Value.LookupsPerMinute)
                return (backgroundCalls.Peek() + Window).UtcDateTime;

            backgroundCalls.Enqueue(now);
            return null;
        }
    }

    private void PruneOperators(DateTimeOffset now)
    {
        if (now < nextPruneAt) return;
        nextPruneAt = now + Window;
        foreach (var expired in recent.Where(entry => entry.Value.Values.All(lookedUpAt => now - lookedUpAt >= Window))
            .Select(entry => entry.Key).ToArray())
            recent.Remove(expired);
    }
}
