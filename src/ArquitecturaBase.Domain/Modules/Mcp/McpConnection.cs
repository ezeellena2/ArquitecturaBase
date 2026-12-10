using ArquitecturaBase.Domain.Common;

namespace ArquitecturaBase.Domain.Modules.Mcp;

public sealed class McpConnection : Entity, IAuditable
{
    private McpConnection() { }

    public McpConnection(Guid id, string name, string url, McpAuthMode authMode, string? headerName,
        string? protectedSecret, bool isEnabled) : base(id)
    {
        Name = name;
        Url = url;
        AuthMode = authMode;
        HeaderName = headerName;
        ProtectedSecret = protectedSecret;
        IsEnabled = isEnabled;
    }

    public string Name { get; private set; } = null!;
    public string Url { get; private set; } = null!;
    public McpAuthMode AuthMode { get; private set; }
    public string? HeaderName { get; private set; }
    public string? ProtectedSecret { get; private set; }
    public bool IsEnabled { get; private set; }
    public DateTime? LastDiscoveredAtUtc { get; private set; }
    public McpDiscoveryStatus LastDiscoveryStatus { get; private set; }
    public string? LastDiscoveryErrorCode { get; private set; }
    public long Revision { get; private set; } = 1;
    public DateTime CreatedAtUtc { get; private set; }
    public Guid? CreatedBy { get; private set; }
    public DateTime? ModifiedAtUtc { get; private set; }
    public Guid? ModifiedBy { get; private set; }

    public bool Update(string name, string url, McpAuthMode authMode, string? headerName, string? replacementSecret, bool isEnabled)
    {
        var destinationChanged = Url != url || AuthMode != authMode || HeaderName != headerName || replacementSecret is not null;
        if (!destinationChanged && Name == name && IsEnabled == isEnabled)
        {
            return false;
        }

        if (destinationChanged)
        {
            LastDiscoveredAtUtc = null;
            LastDiscoveryStatus = McpDiscoveryStatus.Untested;
            LastDiscoveryErrorCode = null;
        }

        Name = name;
        Url = url;
        AuthMode = authMode;
        HeaderName = headerName;
        ProtectedSecret = authMode == McpAuthMode.None ? null : replacementSecret ?? ProtectedSecret;
        IsEnabled = isEnabled;
        Revision++;
        return destinationChanged;
    }

    public void RecordDiscovery(DateTime nowUtc, string? errorCode)
    {
        LastDiscoveredAtUtc = nowUtc;
        LastDiscoveryErrorCode = errorCode;
        LastDiscoveryStatus = errorCode is null ? McpDiscoveryStatus.Succeeded : McpDiscoveryStatus.Failed;
        Revision++;
    }

    public static bool TryHttpsEndpoint(string url, out Uri? endpoint)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out endpoint) && endpoint.Scheme == Uri.UriSchemeHttps &&
            endpoint.UserInfo.Length == 0 && endpoint.Fragment.Length == 0 && endpoint.Query.Length == 0 &&
            endpoint.Port > 0 && endpoint.AbsoluteUri.Length <= 2048 &&
            endpoint.HostNameType is UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6)
        {
            return true;
        }

        endpoint = null;
        return false;
    }
}
