using System.Diagnostics;
using System.Text.RegularExpressions;

namespace ArquitecturaBase.ArchitectureTests.Modules.Helpdesk;

/// <summary>
/// The guide for removing Support must name every piece outside the module folders, and its final search must find
/// only what the guide tells to edit.
/// </summary>
public sealed partial class HelpdeskRemovalGuideTests
{
    [Fact]
    public void The_guide_names_every_editorconfig_section_of_the_module()
    {
        var guide = Guide();
        var sections = File.ReadAllLines(Path.Combine(SolutionRoot.FullPath, ".editorconfig"))
            .Where(line => line.StartsWith('[') && line.Contains("/Modules/Helpdesk/", StringComparison.Ordinal))
            .Select(line => line.Trim())
            .ToList();

        Assert.NotEmpty(sections);
        Assert.All(sections, section => Assert.Contains($"`{section}`", guide, StringComparison.Ordinal));
    }

    [Fact]
    public void The_final_search_finds_only_files_the_guide_tells_to_edit()
    {
        var unexpected = UnexpectedMatches();

        Assert.True(unexpected.Count == 0, $"The final search finds files the guide does not tell to edit: {string.Join(", ", unexpected)}");
    }

    [Theory]
    [InlineData(".artifacts/publish")]
    [InlineData(".test-artifacts")]
    public void The_final_search_skips_files_git_ignores_like_git_grep(string ignoredFolder)
    {
        var folder = Path.Combine(SolutionRoot.FullPath, ignoredFolder, $"{nameof(HelpdeskRemovalGuideTests)}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "bundle.js"), "fetch('api/helpdesk'); // ArquitecturaBase.Api.Modules.Helpdesk");

            var unexpected = UnexpectedMatches();

            Assert.DoesNotContain(unexpected, path => path.StartsWith(ignoredFolder + "/", StringComparison.Ordinal));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_final_search_includes_untracked_files_that_git_does_not_ignore()
    {
        var relativePath = $"tests/ArquitecturaBase.ArchitectureTests/{nameof(HelpdeskRemovalGuideTests)}-{Guid.NewGuid():N}.txt";
        var fullPath = Path.Combine(SolutionRoot.FullPath, relativePath);
        File.WriteAllText(fullPath, "// Helpdesk:Worker:ProcessInBackground");
        try
        {
            var unexpected = UnexpectedMatches();

            Assert.Contains(relativePath, unexpected);
        }
        finally
        {
            File.Delete(fullPath);
        }
    }

    private static List<string> UnexpectedMatches()
    {
        var guide = Guide();
        var search = FinalSearch().Match(guide);
        Assert.True(search.Success, "The guide needs the backend search of «Sin rastros» as `git grep -nE '…' -- . ':!…'`.");
        var options = search.Groups["flags"].Value.Contains('i', StringComparison.Ordinal) ? RegexOptions.IgnoreCase : RegexOptions.None;
        var pattern = new Regex(search.Groups["pattern"].Value, options, TimeSpan.FromSeconds(1));
        var excluded = ExcludedPath().Matches(search.Groups["paths"].Value).Select(match => match.Groups[1].Value).ToList();

        return SourceFiles()
            .Where(path => !excluded.Any(prefix => path == prefix || path.StartsWith(prefix + "/", StringComparison.Ordinal)))
            .Where(path => !RemovedWithTheModule(path))
            .Where(path => pattern.IsMatch(File.ReadAllText(Path.Combine(SolutionRoot.FullPath, path))))
            .Where(path => !guide.Contains($"`{path}`", StringComparison.Ordinal) && !guide.Contains($"`{Path.GetFileName(path)}`", StringComparison.Ordinal))
            .ToList();
    }

    private static string Guide() =>
        File.ReadAllText(Path.Combine(SolutionRoot.FullPath, "docs", "guides", "quitar-soporte.md"));

    private static bool RemovedWithTheModule(string path) =>
        path.Contains("/Modules/Helpdesk/", StringComparison.Ordinal);

    // The files `git grep` reads plus untracked non-ignored files, never what git ignores (the React copied to `wwwroot`, a
    // local `dotnet publish` in `.artifacts`, test outputs). Including `--others --exclude-standard` catches new files before
    // `git add`.
    private static List<string> SourceFiles()
    {
        var git = new ProcessStartInfo("git", ["ls-files", "--cached", "--others", "--exclude-standard", "-z"])
        {
            WorkingDirectory = SolutionRoot.FullPath,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(git) ?? throw new InvalidOperationException("git could not be started.");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.True(process.ExitCode == 0, $"git ls-files failed with exit code {process.ExitCode}.");

        return output.Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(path => File.Exists(Path.Combine(SolutionRoot.FullPath, path)))
            .ToList();
    }

    [GeneratedRegex(@"## Sin rastros\s+```bash\s+git grep -n(?<flags>[a-zA-Z]*) '(?<pattern>[^']+)' -- \.(?<paths>[^\r\n]*)")]
    private static partial Regex FinalSearch();

    [GeneratedRegex(@"':!([^']+)'")]
    private static partial Regex ExcludedPath();
}
