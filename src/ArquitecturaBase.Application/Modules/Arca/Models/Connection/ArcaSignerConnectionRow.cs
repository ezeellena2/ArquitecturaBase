namespace ArquitecturaBase.Application.Modules.Arca.Models.Connection;

/// <summary>The connection and the validity of its loaded active certificate, without signing material.</summary>
public sealed record ArcaSignerConnectionRow(Guid ConnectionId, bool CertificateLoaded, DateTime? CertificateNotAfterUtc);
