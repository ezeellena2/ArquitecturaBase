namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;

/// <summary>The emoji of a form or a catalog, saved against the one that was read; null is none (IW1-B).</summary>
public sealed record SetFormItemIconRequest(string? ExpectedIcon, string? Icon);

public sealed record FormItemIconResponse(string? Icon);
