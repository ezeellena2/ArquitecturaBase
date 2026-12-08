using System.Text.RegularExpressions;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Notifications;
using ArquitecturaBase.Application.Models.Notifications;

namespace ArquitecturaBase.Application.Channels;

/// <summary>
/// Catálogo compuesto de tipos de aviso en vivo del núcleo y de cada módulo habilitado (ADR 0043).
/// Falla al componerse si un tipo no respeta <c>&lt;prefijo&gt;.&lt;nombre&gt;</c>, si invade <c>system.*</c>, si se repite
/// entre fuentes o si pide un permiso que no existe en <see cref="IPermissionCatalog"/>.
/// </summary>
internal sealed partial class LiveNoticeCatalog : ILiveNoticeCatalog
{
    private const string ReservedSystemPrefix = "system.";

    private readonly Dictionary<string, IReadOnlyCollection<string>> _permissionsByType = new(StringComparer.Ordinal)
    {
        [SystemLiveNotices.Permissions] = [],
    };

    public LiveNoticeCatalog(IPermissionCatalog permissionCatalog, IEnumerable<ILiveNoticeTypeSource> sources)
    {
        ArgumentNullException.ThrowIfNull(permissionCatalog);
        ArgumentNullException.ThrowIfNull(sources);

        var types = new List<string> { SystemLiveNotices.Permissions };

        foreach (var source in sources)
        {
            foreach (var (type, permissions) in source.NoticePermissions)
            {
                if (string.IsNullOrWhiteSpace(type)
                    || !NoticeTypeFormat().IsMatch(type)
                    || type.StartsWith(ReservedSystemPrefix, StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Live notice type '{type}' is invalid or uses the reserved 'system.' prefix.");
                }

                if (_permissionsByType.ContainsKey(type))
                {
                    throw new InvalidOperationException($"Live notice type '{type}' is declared more than once.");
                }

                ArgumentNullException.ThrowIfNull(permissions);
                foreach (var permission in permissions)
                {
                    if (!permissionCatalog.Contains(permission))
                    {
                        throw new InvalidOperationException(
                            $"Live notice type '{type}' requires permission '{permission}', which is not in the permission catalog.");
                    }
                }

                _permissionsByType.Add(type, [.. permissions.Distinct(StringComparer.Ordinal)]);
                types.Add(type);
            }
        }

        Types = types.AsReadOnly();
    }

    public IReadOnlyCollection<string> Types { get; }

    public bool Contains(string type) => !string.IsNullOrWhiteSpace(type) && _permissionsByType.ContainsKey(type);

    public IReadOnlyCollection<string> RequiredPermissions(string type) =>
        _permissionsByType.TryGetValue(type, out var permissions) ? permissions : [];

    [GeneratedRegex(@"^[a-z][a-z0-9-]*(\.[a-z][a-z0-9-]*)+$")]
    private static partial Regex NoticeTypeFormat();
}
