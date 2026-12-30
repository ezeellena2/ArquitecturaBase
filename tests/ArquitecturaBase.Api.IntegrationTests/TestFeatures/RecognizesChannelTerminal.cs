using ArquitecturaBase.Application.Models.Assistant;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;

// Lets a composition test pass a recovered proposal to the installed channel without importing its module.
internal delegate bool RecognizesChannelTerminal(AssistantObservedProposal proposal);
