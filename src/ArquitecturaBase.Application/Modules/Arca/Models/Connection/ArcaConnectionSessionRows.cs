using ArquitecturaBase.Domain.Modules.Arca.Connection;

namespace ArquitecturaBase.Application.Modules.Arca.Models.Connection;

public sealed record ArcaConnectionIdentityRow(Guid Id, ArcaEnvironment Environment, string Cuit);

public sealed record ArcaConnectionSessionRow(Guid Id, ArcaConnectionStatus Status, string[] EnabledServices,
    ArcaSigningCertificateRow? Certificate);
