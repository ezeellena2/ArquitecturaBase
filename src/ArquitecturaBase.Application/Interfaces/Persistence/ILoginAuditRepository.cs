using ArquitecturaBase.Domain.Authentication;

namespace ArquitecturaBase.Application.Interfaces.Persistence;

public interface ILoginAuditRepository
{
    void Add(LoginAudit audit);
}
