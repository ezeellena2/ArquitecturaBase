using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.Mcp;

public static class McpErrors
{
    public static readonly Error ConnectionNotFound = Error.NotFound("Mcp.Connection.NotFound", "The MCP connection was not found.");
    public static readonly Error ConnectionConflict = Error.Conflict("Mcp.Connection.RevisionConflict", "The MCP connection changed.");
    public static readonly Error DestinationNotAllowed = Error.Validation("Mcp.Connection.DestinationNotAllowed", "The MCP destination is not allowed.");
    public static readonly Error Unavailable = Error.ServiceUnavailable("Mcp.Connection.Unavailable", "The MCP server is unavailable.");
    public static readonly Error Timeout = Error.ServiceUnavailable("Mcp.Connection.Timeout", "The MCP server did not answer in time.");
    public static readonly Error ResponseInvalid = Error.ServiceUnavailable("Mcp.Connection.ResponseInvalid", "The MCP response is invalid.");
    public static readonly Error CredentialUnavailable = Error.ServiceUnavailable("Mcp.Connection.CredentialUnavailable", "The stored MCP credential is unavailable.");
    public static readonly Error ToolNotFound = Error.NotFound("Mcp.Tool.NotFound", "The MCP tool was not found.");
    public static readonly Error ToolConflict = Error.Conflict("Mcp.Tool.RevisionConflict", "The MCP tool changed.");
    public static readonly Error ToolLimitReached = Error.Conflict("Mcp.Tool.ToolLimitReached", "The installation reached its limit for enabled MCP tools.");
    public static readonly Error NotCompatible = Error.Validation("Mcp.Tool.NotCompatible", "The MCP tool cannot be enabled.");
    public static readonly Error InvalidPermission = Error.Validation("Mcp.Tool.InvalidPermission", "The required permission is not in the active catalog.");
    public static readonly Error ToolForbidden = Error.Forbidden("Mcp.Tool.Forbidden", "The operation cannot use this MCP tool.");
    public static readonly Error InvalidArguments = Error.Validation("Mcp.Tool.InvalidArguments", "The MCP tool arguments do not match the approved schema.");

    public static ValidationError SecretRequired(string message) => new("Mcp.Connection.SecretRequired",
        "The MCP connection requires a credential.", new Dictionary<string, string[]> { ["secret"] = [message] });
}
