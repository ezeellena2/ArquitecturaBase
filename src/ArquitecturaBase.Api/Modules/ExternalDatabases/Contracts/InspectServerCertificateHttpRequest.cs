namespace ArquitecturaBase.Api.Modules.ExternalDatabases.Contracts;

/// <param name="Content">The certificate file as the administrator chose it, in base64: a .cer, .crt or .pem.</param>
public sealed record InspectServerCertificateHttpRequest(string Content);
