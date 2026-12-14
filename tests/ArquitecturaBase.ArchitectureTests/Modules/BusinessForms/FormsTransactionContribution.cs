using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.ArchitectureTests.Support;
namespace ArquitecturaBase.ArchitectureTests.Modules.BusinessForms;
internal sealed class FormsTransactionContribution : IModuleArchitectureContribution
{
    public IReadOnlyCollection<Type> CapabilityReadPorts =>
        [typeof(IFormPersonDataReader), typeof(IFormSelectionReader), typeof(IFormMissingRequestReader), typeof(IFormResponseReader), typeof(IFormSuggestionReader), typeof(IFormCatalogReader), typeof(IFormCatalogFilterReader), typeof(IFormRuleReader), typeof(IFormPdfDesignReader), typeof(IFormAuthoringReader),
            typeof(IFormReceivedDocumentReader),
            // AB-338, E4: what a load conversed with the assistant makes of its proposal, read without saving.
            typeof(IFormEntryReader)];
    public IReadOnlyCollection<string> LockOwners => ["ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.FormAdvisoryLockKeys"];
    public IReadOnlyCollection<string> LockPrefixes => ["forms:", "forms:definition:"];
    // EC-6: el borrado de un catálogo sin uso saca sus opciones y sus membresías por conjunto, sin cargarlas. La opción sólo es
    // IAuditable, que el interceptor completa al agregar o cambiar; una baja física no saltea nada.
    public IReadOnlyCollection<string> BulkUpdateOwners =>
        ["ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Repositories.FormCatalogRepository"];

    // R8 (ResourceLockKeyTests): lo que cada clave sin recurso protege para todo el módulo, y quién lo cambia.
    private const string FormServices = "ArquitecturaBase.Application.Modules.BusinessForms.Services.";
    private const string FormChannels = "ArquitecturaBase.Application.Modules.BusinessForms.Channels.";
    private const string PersonAttributesRead = "AB-360";

    public IReadOnlyDictionary<string, string> GlobalLocks { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["forms:definitions"] = "Nombre y prefijo únicos entre todos los formularios: lo toman el alta, el cambio de nombre o de prefijo, los "
            + "datos de personas que los formularios nombran y la purga (EC-3, ADR 0044). Lo demás de un formulario toma forms:definition:{id}.",
        ["forms:folders"] = "El árbol de carpetas se valida entero, sin ciclos ni nombres repetidos (CP1-A).",
        ["forms:missing-requests"] = "Los pedidos de formularios que faltan se agrupan por tema: uno nuevo crea o reabre su tema sin duplicarlo.",
        ["forms:person-attributes"] = "Los datos de personas tienen clave única y un tope: crearlos o cambiarlos los cuenta a todos.",
        ["forms:settings"] = "Configuración › Formularios es una sola fila (RC4-A).",
    };

    public IReadOnlyCollection<string> GlobalLockUseCases { get; } =
    [
        .. GlobalLockUse.Of("forms:definitions", FormChannels, "BusinessFormAuthoringProposalChannel.CreateAsync"),
        .. GlobalLockUse.Of("forms:definitions", FormServices,
            "FormDocumentDraftService.CreateAsync", "FormDraftProposalService.CreateAsync", "FormDraftProposalService.CreateFromChannelAsync",
            "FormDraftProposalService.CreateFromDocumentsAsync", "FormDraftRetentionService.PurgeExpiredResultsAsync", "FormDraftService.CreateAsync",
            "FormDraftService.UpdateAsync", "FormLibraryService.AddAsync", "FormPersonDataService.CreateAttributeAsync",
            "FormPersonDataService.UpdateAttributeAsync"),
        .. GlobalLockUse.Of("forms:folders", FormServices,
            "FormCatalogFeedService.ApplyAsync", "FormCatalogService.DeleteAsync", "FormFolderItemService.SetAsync", "FormFolderService.CreateAsync",
            "FormFolderService.DeleteAsync", "FormFolderService.SetFormsAsync", "FormFolderService.UpdateAsync", "FormLibraryService.AddAsync"),
        .. GlobalLockUse.Of("forms:missing-requests", FormServices,
            "FormMissingRequestService.CaptureAsync", "FormMissingRequestService.DiscardAsync", "FormMissingRequestService.ReviewAsync",
            "FormReceivedDocumentChannelService.ChooseOtherAsync"),
        .. GlobalLockUse.Of("forms:person-attributes", FormServices,
            "FormPersonDataService.CreateAttributeAsync", "FormPersonDataService.UpdateAttributeAsync"),
        .. GlobalLockUse.Of("forms:settings", FormServices, "FormSettingsService.UpdateAsync"),
        // La lectura de un documento o la propuesta de un formulario con IA gasta del presupuesto de la instalación.
        .. GlobalLockUse.Of("ai-assistant-budget:installation", FormServices, "FormDocumentAuthoringService.RequestAsync",
            "FormReceivedDocumentExtractionService.RequestAsync", "FormReceivedDocumentExtractionService.RereadAsync"),
        .. GlobalLockUse.Of("ai-connection:installation", FormServices, "FormDocumentAuthoringService.RequestAsync",
            "FormReceivedDocumentExtractionService.RequestAsync", "FormReceivedDocumentExtractionService.RereadAsync"),
        // Emitir o anular un comprobante es una escritura de ARCA, que toma su conexión.
        .. GlobalLockUse.Of("arca-connection:installation", FormServices, "FormActionEffectService.ExecuteAsync", "FormIssueActionService.ExecuteAsync"),
    ];

    // R3 (BoundedReaderQueryTests): el detalle de un catálogo revisa con expresiones regulares la presentación de todas sus
    // opciones en cada lectura (5.6 de la propuesta de reglas del 8/12).
    public IReadOnlyDictionary<string, string> UnboundedSqlReaders { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers.FormCatalogReader"] = "AB-359",
    };

    // Leen los datos de personas, sin cambiarlos, bajo su lock exclusivo: guardar los datos de una persona, o el borrador de un
    // formulario con filtros por persona, pone en fila a todos los demás.
    public IReadOnlyDictionary<string, string> GlobalLockDebt { get; } =
        ((string[])
        [
            .. GlobalLockUse.Of("forms:person-attributes", FormChannels, "BusinessFormAuthoringProposalChannel.CreateAsync"),
            .. GlobalLockUse.Of("forms:person-attributes", FormServices,
                "FormDocumentDraftService.CreateAsync", "FormDraftProposalService.CreateAsync", "FormDraftProposalService.CreateFromChannelAsync",
                "FormDraftProposalService.CreateFromDocumentsAsync", "FormDraftService.CreateAsync", "FormDraftService.UpdateAsync",
                "FormLibraryService.AddAsync", "FormPersonDataService.SaveDataAsync"),
        ]).ToDictionary(entry => entry, _ => PersonAttributesRead, StringComparer.Ordinal);
    // FormRecordReadBatch es un lote de filas (FormRecordStoredRow y FormResponseVersionRow), no una fila.
    // StructuredFormVersionReference es el modelo neutral del puerto de retiro, que el lector devuelve tal cual.
    public IReadOnlyCollection<Type> ReaderOutputExceptions => [typeof(FormRecordReadBatch), typeof(StructuredFormVersionReference)];

    // Sin límite propio, corren más de un límite ajeno (ADR 0001, enmienda del 2026-12-06):
    // - Coordinadores de pasos, que el worker de las acciones corre entre la reserva y la confirmación: la emisión encola el comprobante
    //   en el emisor y después le pasa la revisión, o anula y encola la reversión; el aviso corre el envío de cada destinatario en su canal.
    // - La biblioteca reintenta la misma alta cuando otra copia creó el catálogo (F21): sólo guarda un intento.
    // - El canal de autoría corre una de dos altas según la propuesta: el IL cuenta las dos ramas.
    public IReadOnlyCollection<string> StepCoordinators =>
    [
        "ArquitecturaBase.Application.Modules.BusinessForms.Services.FormIssueActionService",
        "ArquitecturaBase.Application.Modules.BusinessForms.Services.FormActionEffectService",
        "ArquitecturaBase.Application.Modules.BusinessForms.Services.FormLibraryService",
        "ArquitecturaBase.Application.Modules.BusinessForms.Channels.BusinessFormAuthoringProposalChannel",
    ];

    public IReadOnlyDictionary<string, string> BoundedTechnicalWaitTypes { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ArquitecturaBase.Infrastructure.Modules.BusinessForms.Documents.FormDocumentReader"] =
                "Plazo máximo de apertura de PDF con Task.WhenAny dentro de una lectura activa, nunca un sondeo en segundo plano.",
        };
}
