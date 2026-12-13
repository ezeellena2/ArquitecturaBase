using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.ArchitectureTests.Support;
namespace ArquitecturaBase.ArchitectureTests.Modules.BusinessForms;
internal sealed class FormsTransactionContribution : IModuleArchitectureContribution
{
    public IReadOnlyCollection<Type> CapabilityReadPorts =>
        [typeof(IFormPersonDataReader), typeof(IFormSelectionReader), typeof(IFormMissingRequestReader), typeof(IFormResponseReader), typeof(IFormSuggestionReader), typeof(IFormCatalogReader), typeof(IFormCatalogFilterReader), typeof(IFormRuleReader), typeof(IFormPdfDesignReader), typeof(IFormAuthoringReader),
            typeof(IFormReceivedDocumentReader)];
    public IReadOnlyCollection<string> LockOwners => ["ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.FormAdvisoryLockKeys"];
    public IReadOnlyCollection<string> LockPrefixes => ["forms:", "forms:definition:"];
    // EC-6: el borrado de un catálogo sin uso saca sus opciones y sus membresías por conjunto, sin cargarlas. La opción sólo es
    // IAuditable, que el interceptor completa al agregar o cambiar; una baja física no saltea nada.
    public IReadOnlyCollection<string> BulkUpdateOwners =>
        ["ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Repositories.FormCatalogRepository"];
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
