using Microsoft.AspNetCore.Mvc;

namespace ArquitecturaBase.Api.Modules.WhatsApp.Contracts;

/// <summary>
/// Optionally includes the diagnosis for each affected row alongside the published primary issue. The state is the one Meta answered
/// last, shared for five minutes; <c>refresh</c> («Volver a comprobar») asks Meta again (AB-361).
/// </summary>
public sealed record WhatsAppConnectionQuery(
    [param: FromQuery(Name = "includeIssues")] bool IncludeIssues = false,
    [param: FromQuery(Name = "refresh")] bool Refresh = false);
