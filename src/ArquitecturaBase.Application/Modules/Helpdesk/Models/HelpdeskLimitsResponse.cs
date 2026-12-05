using System.Text.Json.Serialization;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>
/// Lo que la pantalla «Nuevo pedido» necesita antes de enviar: cuántas capturas y cuánto video (0 sin almacenamiento privado),
/// sus tipos y duración máxima de grabación, los largos del título y la descripción, la versión de la Api y, desde la fase 5,
/// <c>classifies</c>, que va sólo cuando la instalación clasifica los pedidos con su IA (JT53). Los topes y los tipos del video van sólo
/// con almacenamiento privado, con el mismo criterio: lo nuevo sale cuando dice algo, y una pestaña anterior lo tolera.
/// </summary>
public sealed record HelpdeskLimitsResponse(
    int MaxCaptures,
    long MaxCaptureBytes,
    IReadOnlyList<string> AcceptedTypes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long MaxVideoBytes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int MaxRecordingSeconds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? VideoTypes,
    int MaxTitleLength,
    int MaxDescriptionLength,
    string Version,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Classifies = false);
