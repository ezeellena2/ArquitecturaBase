namespace ArquitecturaBase.Api.Modules.ArtificialIntelligence.Contracts;
/// <summary>ADR 0046: check the saved connection at its expected revision; the requestId makes a retry answer the same check.</summary>
public sealed record CheckAiConnectionHttpRequest(Guid RequestId, long ExpectedRevision);
