using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

public sealed record ExternalDatabaseTestRow(Guid Id, ExternalDatabaseTarget Target, ExternalDatabasePassword Password,
    long Revision)
{
    public override string ToString() => "ExternalDatabaseTestRow { [REDACTED] }";
}
