using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Models;

/// <summary>Configuración › Soporte: each number with its current value, and the revision a save brings back.</summary>
public sealed record HelpdeskSettingsResponse(int MaxVideoMiB, int MaxRecordingMinutes, int ClosedRequestRetentionDays, int ConfirmationDays,
    long Revision)
{
    public static HelpdeskSettingsResponse From(HelpdeskSettings settings) =>
        new(settings.MaxVideoMiB, settings.MaxRecordingMinutes, settings.ClosedRequestRetentionDays, settings.ConfirmationDays, settings.Revision);
}

public sealed record UpdateHelpdeskSettingsRequest(long? ExpectedRevision, int? MaxVideoMiB, int? MaxRecordingMinutes, int? ClosedRequestRetentionDays,
    int? ConfirmationDays);
