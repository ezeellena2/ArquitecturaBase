using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Files;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Los topes de «Nuevo pedido»: las capturas y el video dependen del almacenamiento privado (0 sin él) y los del video, de
/// Configuración › Soporte; los largos son los de la entidad, y la versión, la de la Api. Desde la fase 5 (JT53) dice además si
/// la instalación clasifica los pedidos, que es cuando su IA está disponible (<see cref="HelpdeskClassificationService.Available"/>),
/// leído en cada pedido por el puerto neutral: sin el módulo de IA, la versión apagada del núcleo dice que no está instalada.
/// </summary>
internal sealed class HelpdeskLimitsService(
    IPrivateFileStore files,
    IHelpdeskSettingsReader settings,
    IHelpdeskAppVersion appVersion,
    IAssistantOperations assistant,
    ILogger<HelpdeskLimitsService> logger) : IHelpdeskLimitsService
{
    public Task<Result<HelpdeskLimitsResponse>> GetAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<HelpdeskLimitsResponse>>(logger, "GetHelpdeskLimits", async () =>
        {
            var current = await settings.FindAsync(cancellationToken);
            var availability = await assistant.GetAvailabilityAsync(cancellationToken);
            return new HelpdeskLimitsResponse(
                MaxCapturesWith(files),
                HelpdeskRequest.MaxAttachmentBytes,
                HelpdeskRequest.AttachmentContentTypes,
                files.IsAvailable ? current.MaxVideoMiB * 1024L * 1024L : 0L,
                files.IsAvailable ? current.MaxRecordingMinutes * 60 : 0,
                files.IsAvailable ? HelpdeskRequest.VideoContentTypes : null,
                HelpdeskRequest.MaxTitleLength,
                HelpdeskRequest.MaxDescriptionLength,
                appVersion.Version,
                availability.State == HelpdeskClassificationService.Available);
        });

    /// <summary>Las capturas de un pedido: las de la entidad, o ninguna sin almacenamiento privado. El alta acepta lo mismo.</summary>
    internal static int MaxCapturesWith(IPrivateFileStore files) => files.IsAvailable ? HelpdeskRequest.MaxAttachments : 0;
}
