using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Domain.UnitTests.Modules.ArtificialIntelligence;

// AB-433: a cut over a byte budget keeps the same code for everyone and carries, only for the turn's log, which budget and by how much.
public sealed class AiAssistantLimitErrorTests
{
    [Fact]
    public void A_cut_over_a_budget_keeps_the_code_and_says_which_budget_and_by_how_much()
    {
        var error = AiAssistantErrors.LimitExceededBy("ContinuationBytes", 140000, 131072);

        Assert.Equal(AiAssistantErrors.LimitExceeded.Code, error.Code);
        Assert.Equal(("ContinuationBytes", 140000L, 131072L), AiAssistantErrors.LimitOf(error));
    }

    [Fact]
    public void A_limit_without_its_budget_or_another_error_says_nothing()
    {
        Assert.Null(AiAssistantErrors.LimitOf(AiAssistantErrors.LimitExceeded));
        Assert.Null(AiAssistantErrors.LimitOf(AiAssistantErrors.WithProviderStatus(AiAssistantErrors.ProviderLimited, 429)));
    }
}
