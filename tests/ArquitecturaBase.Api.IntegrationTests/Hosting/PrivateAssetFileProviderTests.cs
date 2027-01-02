using ArquitecturaBase.Api.Hosting;
using Microsoft.Extensions.FileProviders;

namespace ArquitecturaBase.Api.IntegrationTests.Hosting;

/// <summary>
/// One package carries the web files of every private module (ADR 0048): an installation serves the ones of its own, and for the
/// others the file does not exist, whichever way the address is written.
/// </summary>
public sealed class PrivateAssetFileProviderTests : IDisposable
{
    private readonly string _webRoot = Directory.CreateTempSubdirectory("private-assets-").FullName;
    private readonly PhysicalFileProvider _physical;
    private readonly PrivateAssetFileProvider _files;

    public PrivateAssetFileProviderTests()
    {
        foreach (var name in (string[])["assets/main.js", "assets/modules/Windmill/Landing.js", "assets/modules/Orchard/Landing.js", "assets/modulesother.js"])
        {
            var file = Path.Combine(_webRoot, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, name);
        }

        _physical = new PhysicalFileProvider(_webRoot);
        _files = new PrivateAssetFileProvider(_physical, _webRoot, module => module == "Windmill");
    }

    public void Dispose()
    {
        _physical.Dispose();
        Directory.Delete(_webRoot, recursive: true);
    }

    [Theory]
    [InlineData("/assets/main.js")]
    [InlineData("/assets/modulesother.js")]
    [InlineData("/assets/modules/Windmill/Landing.js")]
    public void The_common_files_and_the_ones_of_a_module_turned_on_are_served(string path) =>
        Assert.True(_files.GetFileInfo(path).Exists);

    [Theory]
    [InlineData("/assets/modules/Orchard/Landing.js")]
    [InlineData("/assets//modules/Orchard/Landing.js")]
    [InlineData("//assets/modules//Orchard/Landing.js")]
    [InlineData("/assets/./modules/Orchard/Landing.js")]
    [InlineData("/assets/modules/Windmill/../Orchard/Landing.js")]
    [InlineData("/assets/modules/missing.js")]
    public void The_files_of_another_module_do_not_exist(string path) =>
        Assert.False(_files.GetFileInfo(path).Exists);
}
