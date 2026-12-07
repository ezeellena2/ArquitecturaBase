using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Services;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.UnitTests.Modules.ArtificialIntelligence;

/// <summary>
/// ADR 0039 (MW2c): una vuelta de la cola del asistente corre el siguiente turno y dice si hace falta otra. Sigue enseguida mientras
/// quedan pendientes; si no pudo tomar ninguno y quedan (sin lugar, el anillo de claves sin verificar, otra versión), vuelve a los
/// 30 s; sin pendientes, ninguna.
/// </summary>
public sealed class AiAssistantTurnServiceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true, 0, null)]
    [InlineData(false, 0, null)]
    [InlineData(true, 2, 0)]
    [InlineData(false, 1, 30)]
    public async Task A_round_asks_for_another_while_turns_wait(bool ran, int pending, int? seconds)
    {
        var reader = new AiAssistantPendingReader { Pending = pending };
        var service = new AiAssistantTurnService(new Runner(ran), reader);

        var next = await service.ProcessNextAsync(Ct);

        Assert.Equal(seconds is { } value ? TimeSpan.FromSeconds(value) : null, next);
    }

    private sealed class Runner(bool ran) : IAiAssistantTurnRunner
    {
        public Task<bool> ProcessNextAsync(CancellationToken cancellationToken) => Task.FromResult(ran);
    }
}
