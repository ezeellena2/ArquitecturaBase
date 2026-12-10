namespace ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;

public interface IMcpSecretProtector
{
    string Protect(Guid connectionId, string value);
}
