using Microsoft.AspNetCore.Mvc;

namespace ArquitecturaBase.Api.Modules.WhatsApp.Contracts;

/// <summary>Optionally includes the diagnosis for each affected row alongside the published primary issue.</summary>
public sealed record WhatsAppConnectionQuery([param: FromQuery(Name = "includeIssues")] bool IncludeIssues = false);
