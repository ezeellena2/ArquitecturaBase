using ArquitecturaBase.Api.IntegrationTests.Support;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>Los Flows de un formulario: publicación por el worker, versiones de perfil, sesiones, la vuelta de una respuesta y el retiro. La ayuda común está en <see cref="WhatsAppFormSendingTestBase"/>.</summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class WhatsAppFormFlowTests(ApiFactory factory) : WhatsAppFormSendingTestBase
{
    private protected override ApiFactory Factory => factory;
}
