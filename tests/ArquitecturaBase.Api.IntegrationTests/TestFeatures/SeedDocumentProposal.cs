using ArquitecturaBase.Application.Models.Assistant;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;

// The published form cannot be sent. For a doubt, also offer a sendable form.
internal delegate Task<AssistantObservedProposal> SeedDocumentProposal(WebApplicationFactory<Program> host, Guid publisher, Guid sender,
    bool doubt, bool blockedFirst, CancellationToken ct);

internal delegate Task<(Guid DefinitionId, AssistantObservedProposal Proposal)> SeedDocumentExtraction(
    WebApplicationFactory<Program> host, Guid publisher, Guid reviewer, CancellationToken ct);
