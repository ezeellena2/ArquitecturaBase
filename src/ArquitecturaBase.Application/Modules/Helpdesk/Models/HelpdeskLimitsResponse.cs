namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Lo que el diálogo necesita antes de enviar: cuántas capturas (0 sin almacenamiento privado), de qué tamaño y tipo, los
/// largos del título y la descripción, y la versión de la Api que va en el pedido.
/// </summary>
public sealed record HelpdeskLimitsResponse(
    int MaxCaptures,
    long MaxCaptureBytes,
    IReadOnlyList<string> AcceptedTypes,
    int MaxTitleLength,
    int MaxDescriptionLength,
    string Version);
