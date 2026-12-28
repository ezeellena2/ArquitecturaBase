using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.ArchitectureTests.Support;

namespace ArquitecturaBase.ArchitectureTests.Modules.ArtificialIntelligence;

public sealed class AiAssistantOperationsBoundaryTests
{
    [Fact]
    public void The_neutral_operations_port_is_an_entry_point_but_its_helper_is_not()
    {
        var assembly = typeof(IAssistantOperations).Assembly;
        var operations = assembly.GetType(
            "ArquitecturaBase.Application.Modules.ArtificialIntelligence.Channels.AiAssistantOperations", throwOnError: true)!;
        // The acceptance and its pieces.
        string[] helpers = ["AiAssistantSubmissionPolicy", "AiAssistantOperationRulesPolicy", "AiAssistantTurnSourcePolicy", "AiAssistantTurnSealPolicy"];
        var submissions = helpers.Select(helper => assembly.GetType(
            "ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services." + helper, throwOnError: true)!);

        Assert.Contains(typeof(IAssistantOperations), operations.GetInterfaces());
        Assert.True(UseCaseEntryPoints.Contains(operations));
        Assert.All(submissions, helper => Assert.False(UseCaseEntryPoints.Contains(helper)));
        Assert.False(UseCaseEntryPoints.Contains(typeof(IAssistantOperations)));
    }
}
