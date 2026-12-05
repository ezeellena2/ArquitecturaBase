using System.Text.Json.Serialization;

namespace ArquitecturaBase.Api.Modules.Helpdesk.Contracts;

/// <summary>Configuración › Soporte (SO33 and SO63): every number, and the revision read.</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record UpdateHelpdeskSettingsHttpRequest(long? ExpectedRevision, int? MaxVideoMiB, int? MaxRecordingMinutes,
    int? ClosedRequestRetentionDays, int? ConfirmationDays);
