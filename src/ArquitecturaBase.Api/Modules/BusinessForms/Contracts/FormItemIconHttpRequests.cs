using System.Text.Json.Serialization;

namespace ArquitecturaBase.Api.Modules.BusinessForms.Contracts;

/// <summary>The emoji of a form or a catalog, with the one that was read; null is none (IW1-B).</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SetFormItemIconHttpRequest(string? ExpectedIcon, string? Icon);
