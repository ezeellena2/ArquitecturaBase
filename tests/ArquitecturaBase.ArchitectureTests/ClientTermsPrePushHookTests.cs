using System.Diagnostics;
using System.Text;

namespace ArquitecturaBase.ArchitectureTests;

public sealed class ClientTermsPrePushHookTests
{
    private const string FictionalTerm = "fictional-tenant-alpha";

    [Fact]
    public void Hook_script_uses_lf_line_endings()
    {
        var hookPath = Path.Combine(SolutionRoot.FullPath, "harnesses", "git-hooks", "pre-push");
        Assert.True(File.Exists(hookPath), $"Missing hook script at {hookPath}.");
        var content = File.ReadAllText(hookPath, Encoding.UTF8);
        Assert.StartsWith("#!/usr/bin/env bash\n", content, StringComparison.Ordinal);
        Assert.DoesNotContain("\r", content, StringComparison.Ordinal);
    }

    [Fact]
    public void Push_fails_closed_when_the_client_terms_file_is_missing_or_has_no_active_terms()
    {
        using var repo = new TemporaryGitRepository();
        repo.WriteAndCommit("notes.txt", "Generic capability description.\n", "feat: add generic note");

        var missingTermsPath = Path.Combine(repo.RootPath, "missing-client-terms.txt");
        var missingResult = repo.Push(missingTermsPath);
        Assert.NotEqual(0, missingResult.ExitCode);
        Assert.Contains("not found", missingResult.Output, StringComparison.OrdinalIgnoreCase);

        var emptyTermsPath = Path.Combine(repo.RootPath, "empty-client-terms.txt");
        File.WriteAllText(emptyTermsPath, "# Comment only\n   \n", Encoding.UTF8);
        var emptyResult = repo.Push(emptyTermsPath);
        Assert.NotEqual(0, emptyResult.ExitCode);
        Assert.Contains("no active terms", emptyResult.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("Generic file content.\n", "docs: mention FICTIONAL-TENANT-ALPHA rollout")]
    [InlineData("Configured label: Fictional-Tenant-Alpha\n", "test: add fictional option")]
    public void Push_blocks_a_commit_with_a_listed_term_without_printing_the_secret_term(string fileContent, string commitMessage)
    {
        using var repo = new TemporaryGitRepository();
        var termsPath = Path.Combine(repo.RootPath, "client-terms.txt");
        File.WriteAllText(termsPath, $"# Private list outside the repository\r\n\r\n{FictionalTerm}\r\n", Encoding.UTF8);
        var commitSha = repo.WriteAndCommit("sample.txt", fileContent, commitMessage);

        var result = repo.Push(termsPath);

        Assert.NotEqual(0, result.ExitCode);
        Assert.Contains(commitSha, result.Output, StringComparison.Ordinal);
        Assert.Contains("line 3", result.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(FictionalTerm, result.Output, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Push_allows_clean_initial_and_incremental_commits()
    {
        using var repo = new TemporaryGitRepository();
        var termsPath = Path.Combine(repo.RootPath, "client-terms.txt");
        File.WriteAllText(termsPath, $"# Private list\n{FictionalTerm}\n", Encoding.UTF8);

        repo.WriteAndCommit("first.txt", "Generic configurable behavior.\n", "feat: add configurable setting");
        var firstPush = repo.Push(termsPath);
        Assert.True(firstPush.ExitCode == 0, firstPush.Output);

        repo.WriteAndCommit("second.txt", "Follow-up generic test.\n", "test: cover configurable setting");
        var secondPush = repo.Push(termsPath);
        Assert.True(secondPush.ExitCode == 0, secondPush.Output);
    }

    private sealed record CommandResult(int ExitCode, string Output);

    private sealed class TemporaryGitRepository : IDisposable
    {
        public string RootPath { get; } = Path.Combine(Path.GetTempPath(), $"ab-pre-push-{Guid.NewGuid():N}");
        private readonly string _remotePath;
        private readonly string _workPath;

        public TemporaryGitRepository()
        {
            _remotePath = Path.Combine(RootPath, "remote.git");
            _workPath = Path.Combine(RootPath, "work");
            var hooksPath = Path.Combine(RootPath, "hooks");
            Directory.CreateDirectory(_remotePath);
            Directory.CreateDirectory(_workPath);
            Directory.CreateDirectory(hooksPath);

            var sourceHook = Path.Combine(SolutionRoot.FullPath, "harnesses", "git-hooks", "pre-push");
            var targetHook = Path.Combine(hooksPath, "pre-push");
            var normalized = File.ReadAllText(sourceHook, Encoding.UTF8).Replace("\r\n", "\n", StringComparison.Ordinal);
            File.WriteAllBytes(targetHook, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(normalized));
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(targetHook, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            AssertSucceeded(RunGit(_remotePath, ["init", "--bare"]));
            AssertSucceeded(RunGit(_workPath, ["init"]));
            AssertSucceeded(RunGit(_workPath, ["config", "user.name", "Architecture Test"]));
            AssertSucceeded(RunGit(_workPath, ["config", "user.email", "architecture@example.invalid"]));
            AssertSucceeded(RunGit(_workPath, ["config", "commit.gpgsign", "false"]));
            AssertSucceeded(RunGit(_workPath, ["config", "core.hooksPath", hooksPath]));
            AssertSucceeded(RunGit(_workPath, ["remote", "add", "origin", _remotePath]));
        }

        public string WriteAndCommit(string relativePath, string content, string message)
        {
            File.WriteAllText(Path.Combine(_workPath, relativePath), content, Encoding.UTF8);
            AssertSucceeded(RunGit(_workPath, ["add", relativePath]));
            AssertSucceeded(RunGit(_workPath, ["commit", "-m", message]));
            var sha = RunGit(_workPath, ["rev-parse", "HEAD"]);
            AssertSucceeded(sha);
            return sha.Output.Trim();
        }

        public CommandResult Push(string termsFilePath) =>
            RunGit(_workPath, ["push", "origin", "HEAD:refs/heads/main"],
                new Dictionary<string, string?> { ["ARQUITECTURABASE_CLIENT_TERMS_FILE"] = termsFilePath });

        public void Dispose()
        {
            if (!Directory.Exists(RootPath))
            {
                return;
            }

            foreach (var file in Directory.EnumerateFiles(RootPath, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(RootPath, recursive: true);
        }

        private static void AssertSucceeded(CommandResult result) =>
            Assert.True(result.ExitCode == 0, $"Git command failed ({result.ExitCode}): {result.Output}");

        private static CommandResult RunGit(string workingDirectory, IReadOnlyList<string> arguments,
            IReadOnlyDictionary<string, string?>? environment = null)
        {
            var startInfo = new ProcessStartInfo("git", arguments)
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };

            // Isolate from any outer git hook environment variables when running inside another git hook.
            startInfo.Environment.Remove("GIT_DIR");
            startInfo.Environment.Remove("GIT_WORK_TREE");
            startInfo.Environment.Remove("GIT_INDEX_FILE");
            startInfo.Environment.Remove("GIT_OBJECT_DIRECTORY");
            startInfo.Environment.Remove("GIT_ALTERNATE_OBJECT_DIRECTORIES");
            if (environment is not null)
            {
                foreach (var pair in environment)
                {
                    startInfo.Environment[pair.Key] = pair.Value;
                }
            }

            using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("git could not be started.");
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            return new CommandResult(process.ExitCode, stdout.GetAwaiter().GetResult() + stderr.GetAwaiter().GetResult());
        }
    }
}
