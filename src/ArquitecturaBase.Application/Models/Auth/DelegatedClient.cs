namespace ArquitecturaBase.Application.Models.Auth;

/// <summary>Un cliente público habilitado para una sola audiencia de la instalación.</summary>
public sealed record DelegatedClient(string ClientId, string Name, Uri RedirectUri, string Resource, Uri Audience, string Scope)
{
    public const string WebClientId = "web";
    public const string ApiResource = "arquitecturabase-api";
}
