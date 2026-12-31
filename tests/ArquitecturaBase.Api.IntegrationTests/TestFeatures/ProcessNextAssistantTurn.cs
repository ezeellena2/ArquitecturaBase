namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;

// A composition test can advance the installed engine after the channel has committed its changes.
internal delegate Task<bool> ProcessNextAssistantTurn(CancellationToken cancellationToken);
