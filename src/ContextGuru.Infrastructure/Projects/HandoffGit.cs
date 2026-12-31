using System.ComponentModel;
using ContextGuru.Core.Projects;

namespace ContextGuru.Infrastructure.Projects;

/// <summary>Reads the current Git commit and optional branch for a project without modifying repository state.</summary>
public sealed class HandoffGit(string? searchPath = null, TimeSpan? timeout = null) : IGitRevisionReader
{
    static readonly string[] WindowsFileNames = ["git.exe"];
    static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);
    const int MaxOutputChars = 4096;

    static readonly Dictionary<string, string> ReadOnlyEnvironment = new()
    {
        ["GIT_OPTIONAL_LOCKS"] = "0",
        ["GIT_TERMINAL_PROMPT"] = "0",
    };

    readonly string? _searchPath = searchPath;
    readonly TimeSpan _timeout = timeout ?? DefaultTimeout;

    public GitRevision? Read(string projectPath)
    {
        if (!FileSystemProjectResolver.HasGitMarker(projectPath))
        {
            return null;
        }

        var gitPath = BoundedProcess.TryFind("git", WindowsFileNames, _searchPath ?? Environment.GetEnvironmentVariable("PATH"));
        if (gitPath is null)
        {
            return null;
        }

        var commit = RunReadOnly(gitPath, projectPath, "rev-parse", "--verify", "HEAD");
        if (commit is null || !IsFullCommitId(commit))
        {
            return null;
        }

        var branch = RunReadOnly(gitPath, projectPath, "symbolic-ref", "--quiet", "--short", "HEAD");
        return new GitRevision(commit, string.IsNullOrWhiteSpace(branch) ? null : branch);
    }

    internal static string[] BuildArguments(params string[] commandArgs) =>
        ["--no-optional-locks", "-c", "core.fsmonitor=false", "-c", "diff.external=", "-c", "gc.auto=0", "-c", "core.pager=cat", .. commandArgs];

    internal static bool IsFullCommitId(string value) =>
        value.Length is 40 or 64 && value.All(Uri.IsHexDigit);

    string? RunReadOnly(string gitPath, string workingDirectory, params string[] commandArgs)
    {
        try
        {
            var output = BoundedProcess.Run(
                "git",
                gitPath,
                workingDirectory,
                _timeout,
                MaxOutputChars,
                BuildArguments(commandArgs),
                ReadOnlyEnvironment);
            return output.ExitCode == 0 ? output.Stdout.Trim() : null;
        }
        catch (Exception e) when (e is Win32Exception or IOException or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
    }
}
