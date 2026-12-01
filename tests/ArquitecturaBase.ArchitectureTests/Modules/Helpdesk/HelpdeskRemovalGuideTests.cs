using System.Text.RegularExpressions;

namespace ArquitecturaBase.ArchitectureTests.Modules.Helpdesk;

/// <summary>
/// The guide for removing Support must name every piece outside the module folders, and its final search must find
/// only what the guide tells to edit.
/// </summary>
public sealed partial class HelpdeskRemovalGuideTests
{
    private static readonly string[] SkippedFolders = ["bin", "obj", ".git", ".vs", "node_modules", "TestResults", "artifacts"];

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
        var guide = Guide();
        var search = FinalSearch().Match(guide);
        Assert.True(search.Success, "The guide needs the backend search of «Sin rastros» as `git grep -nE '…' -- . ':!…'`.");
        var options = search.Groups["flags"].Value.Contains('i', StringComparison.Ordinal) ? RegexOptions.IgnoreCase : RegexOptions.None;
        var pattern = new Regex(search.Groups["pattern"].Value, options, TimeSpan.FromSeconds(1));
        var excluded = ExcludedPath().Matches(search.Groups["paths"].Value).Select(match => match.Groups[1].Value).ToList();

        var unexpected = SourceFiles()
            .Where(path => !excluded.Any(prefix => path == prefix || path.StartsWith(prefix + "/", StringComparison.Ordinal)))
            .Where(path => !RemovedWithTheModule(path))
            .Where(path => pattern.IsMatch(File.ReadAllText(Path.Combine(SolutionRoot.FullPath, path))))
            .Where(path => !guide.Contains($"`{path}`", StringComparison.Ordinal) && !guide.Contains($"`{Path.GetFileName(path)}`", StringComparison.Ordinal))
            .ToList();

        Assert.True(unexpected.Count == 0, $"The final search finds files the guide does not tell to edit: {string.Join(", ", unexpected)}");
    }

    private static string Guide() =>
        File.ReadAllText(Path.Combine(SolutionRoot.FullPath, "docs", "guides", "quitar-soporte.md"));

    private static bool RemovedWithTheModule(string path) =>
        path.Contains("/Modules/Helpdesk/", StringComparison.Ordinal);

    private static IEnumerable<string> SourceFiles()
    {
        var pending = new Stack<DirectoryInfo>([new DirectoryInfo(SolutionRoot.FullPath)]);
        while (pending.Count > 0)
        {
            var directory = pending.Pop();
            foreach (var child in directory.EnumerateDirectories().Where(child => !SkippedFolders.Contains(child.Name)))
            {
                pending.Push(child);
            }

            foreach (var file in directory.EnumerateFiles())
            {
                yield return Path.GetRelativePath(SolutionRoot.FullPath, file.FullName).Replace('\\', '/');
            }
        }
    }

    [GeneratedRegex(@"## Sin rastros\s+```bash\s+git grep -n(?<flags>[a-zA-Z]*) '(?<pattern>[^']+)' -- \.(?<paths>[^\r\n]*)")]
    private static partial Regex FinalSearch();

    [GeneratedRegex(@"':!([^']+)'")]
    private static partial Regex ExcludedPath();
}
