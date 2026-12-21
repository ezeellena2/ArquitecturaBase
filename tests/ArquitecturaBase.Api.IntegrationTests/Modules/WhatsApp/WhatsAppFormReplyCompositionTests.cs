using ArquitecturaBase.Api.IntegrationTests.Support;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.WhatsApp;

/// <summary>Las respuestas compuestas de un formulario: la vista en la app, archivos, contenido compartido, elegir varias, cálculos y condiciones. La ayuda común está en <see cref="WhatsAppFormSendingTestBase"/>.</summary>
[Collection(ApiTestGroup.Name)]
public sealed partial class WhatsAppFormReplyCompositionTests(ApiFactory factory) : WhatsAppFormSendingTestBase
{
    private protected override ApiFactory Factory => factory;
}
