using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;

/// <summary>
/// Ejecuta un paso completo de relectura de documentos tras publicar un formulario con lectura activa, aislando cada documento en su propio
/// scope (ADR 0039, MW4).
/// </summary>
public interface IFormDocumentRereadProcessor
{
    Task<FormDocumentRereadRoundOutcome> ProcessDueAsync(CancellationToken cancellationToken);
}
