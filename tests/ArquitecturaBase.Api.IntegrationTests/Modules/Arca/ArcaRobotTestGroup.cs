using ArquitecturaBase.Api.IntegrationTests.Support;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Arca;

/// <summary>
/// Los tests del robot de delegación comparten la página simulada de ARCA, que es una por proceso. Van juntos en esta
/// colección, con su propia <see cref="ApiFactory"/>: en serie entre ellos y en paralelo con el resto. En
/// <see cref="ApiTestGroup"/> el reparto los ponía en colecciones distintas, corrían a la vez y se pisaban (AB-150).
/// </summary>
[CollectionDefinition(Name)]
public sealed class ArcaRobotTestGroup : ICollectionFixture<ApiFactory>
{
    public const string Name = "ArcaRobot";
}
