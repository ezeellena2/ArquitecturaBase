using ArquitecturaBase.Api.IntegrationTests.TestFeatures.Modules.Arca;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca.Connection;

/// <summary>
/// <see cref="FakeArcaWeb"/> es una por proceso: si la usaran dos colecciones, correrían a la vez y una le borraría a la otra
/// las claves, los ingresos y los puntos de venta (AB-150). La primera colección que la reinicia queda como dueña y otra
/// falla siempre, no según cómo quede el reparto. Usa una página propia, sin Docker.
/// </summary>
public sealed class FakeArcaWebTests
{
    [Fact]
    public async Task Only_the_collection_that_reset_it_first_can_use_it()
    {
        await using var web = FakeArcaWeb.Start();

        web.Reset("robot");
        web.Reset("robot");

        Assert.Throws<InvalidOperationException>(() => web.Reset("other"));
    }

    [Fact]
    public async Task Starting_it_does_not_take_it_for_any_collection()
    {
        await using var web = FakeArcaWeb.Start();

        web.Reset("robot");

        Assert.Equal(FakeArcaWeb.PlatformKey, web.Keys[FakeArcaWeb.Platform]);
    }
}
