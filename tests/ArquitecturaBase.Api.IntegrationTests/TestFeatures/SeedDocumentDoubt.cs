using ArquitecturaBase.Application.Models.Assistant;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;

// Seed two published candidates in the channel's database and return the engine's proposal. Only the second cannot be sent.
internal delegate Task<AssistantObservedProposal> SeedDocumentDoubt(WebApplicationFactory<Program> host, Guid publisher, Guid sender, CancellationToken ct);
