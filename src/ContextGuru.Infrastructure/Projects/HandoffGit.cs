using System.ComponentModel;
using System.Text;
using ContextGuru.Core.Projects;

namespace ContextGuru.Infrastructure.Projects;

/// <summary>Reads the current Git commit and optional branch for a project without modifying repository state.</summary>
public sealed class HandoffGit(string? searchPath = null, TimeSpan? timeout = null) : IGitRevisionReader
{
    static readonly string[] WindowsFileNames = ["git.exe"];
    static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);
    const int MaxOutputChars = 4096;
    const string HeadsPrefix = "refs/heads/";

    static readonly string[] ClearedEnvironment =
    [
        "GIT_DIR",
        "GIT_WORK_TREE",
        "GIT_COMMON_DIR",
        "GIT_INDEX_FILE",
        "GIT_OBJECT_DIRECTORY",
        "GIT_ALTERNATE_OBJECT_DIRECTORIES",
        "GIT_NAMESPACE",
        "GIT_CEILING_DIRECTORIES",
    ];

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

        var environment = BuildEnvironment(projectPath);
        var commit = RunReadOnly(gitPath, projectPath, environment, "rev-parse", "--verify", "HEAD");
        if (commit is null || !IsFullCommitId(commit))
        {
            return null;
        }

        var fullRef = RunReadOnly(gitPath, projectPath, environment, "symbolic-ref", "--quiet", "HEAD");
        var branch = fullRef is not null && fullRef.StartsWith(HeadsPrefix, StringComparison.Ordinal)
            ? fullRef[HeadsPrefix.Length..]
            : null;
        return new GitRevision(commit, string.IsNullOrWhiteSpace(branch) ? null : branch);
    }

    internal static string[] BuildArguments(params string[] commandArgs) =>
        ["--no-optional-locks", "-c", "core.fsmonitor=false", "-c", "diff.external=", "-c", "gc.auto=0", "-c", "core.pager=cat", .. commandArgs];

    internal static bool IsFullCommitId(string value) =>
        value.Length is 40 or 64 && value.All(Uri.IsHexDigit);

    static Dictionary<string, string> BuildEnvironment(string projectPath)
    {
        var env = new Dictionary<string, string>
        {
            ["GIT_OPTIONAL_LOCKS"] = "0",
            ["GIT_TERMINAL_PROMPT"] = "0",
        };
        if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(projectPath)) is { Length: > 0 } parent)
        {
            env["GIT_CEILING_DIRECTORIES"] = parent;
        }
        return env;
    }

    string? RunReadOnly(string gitPath, string workingDirectory, IReadOnlyDictionary<string, string> environment, params string[] commandArgs)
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
                environment,
                ClearedEnvironment,
                Encoding.UTF8);
            return output.ExitCode == 0 ? output.Stdout.Trim() : null;
        }
        catch (Exception e) when (e is Win32Exception or IOException or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
    }
}
