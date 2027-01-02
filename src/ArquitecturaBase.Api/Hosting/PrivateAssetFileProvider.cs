using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Primitives;

namespace ArquitecturaBase.Api.Hosting;

/// <summary>
/// The web files of a private module (ADR 0048) exist only where that module is turned on: a package carries the ones of every company,
/// each in <c>assets/modules/&lt;Id&gt;</c>. It looks at the file that was found and not at the address, which can name the same file in
/// several ways.
/// </summary>
internal sealed class PrivateAssetFileProvider(IFileProvider files, string webRoot, Func<string, bool> isModuleEnabled) : IFileProvider
{
    private readonly string _modules = Path.GetFullPath(Path.Combine(webRoot, "assets", "modules")) + Path.DirectorySeparatorChar;

    public IFileInfo GetFileInfo(string subpath)
    {
        var file = files.GetFileInfo(subpath);

        return file.PhysicalPath is { } path
            && Path.GetFullPath(path) is var full
            && full.StartsWith(_modules, StringComparison.OrdinalIgnoreCase)
            && !isModuleEnabled(full[_modules.Length..].Split(Path.DirectorySeparatorChar)[0])
                ? new NotFoundFileInfo(subpath)
                : file;
    }

    public IDirectoryContents GetDirectoryContents(string subpath) => files.GetDirectoryContents(subpath);

    public IChangeToken Watch(string filter) => files.Watch(filter);
}
