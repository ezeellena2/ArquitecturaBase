namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

/// <summary>
/// Estado local de un Flow publicado aún no retirado para elegir los listos y programar el próximo aviso cuando vence la última sesión
/// abierta (ADR 0039, MW4, H8).
/// </summary>
public sealed record WhatsAppFlowDeprecationScheduleRow(
    Guid BindingId,
    Guid DefinitionId,
    Guid VersionId,
    DateTime CreatedAtUtc,
    DateTime? LeaseExpiresAtUtc,
    DateTime? NextCheckAtUtc,
    DateTime? OpenSessionExpiresAtUtc,
    bool HasPendingReplies);
