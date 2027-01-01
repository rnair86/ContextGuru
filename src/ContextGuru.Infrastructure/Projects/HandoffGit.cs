using System.ComponentModel;
using System.Text;
using ContextGuru.Core.Projects;

namespace ContextGuru.Infrastructure.Projects;

/// <summary>Reads the current Git commit, optional branch, and changed paths for a project without modifying repository state.</summary>
public sealed class HandoffGit(string? searchPath = null, TimeSpan? timeout = null) : IGitRevisionReader
{
    static readonly string[] WindowsFileNames = ["git.exe"];
    static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);
    const int MaxOutputChars = 4096;
    const int MaxStatusOutputChars = 65_536;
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
    internal int StatusOutputLimitChars { get; init; } = MaxStatusOutputChars;

    public GitRevision? Read(string projectPath)
    {
        var (gitPath, environment) = FindGit(projectPath);
        if (gitPath is null || environment is null)
        {
            return null;
        }
        var commit = RunReadOnly(gitPath, projectPath, environment, "rev-parse", "--verify", "HEAD");
        if (commit is null || !IsFullCommitId(commit))
        {
            return null;
        }

        var branch = ReadBranchName(gitPath, projectPath, environment);
        var changedPaths = ReadChangedPaths(gitPath, projectPath, environment);
        return new GitRevision(commit, branch, changedPaths);
    }

    /// <summary>Reads only the current branch via symbolic-ref. Unlike <see cref="Read"/>, this never runs the changed-paths status scan.</summary>
    public string? ReadBranch(string projectPath)
    {
        var (gitPath, environment) = FindGit(projectPath);
        return gitPath is null || environment is null ? null : ReadBranchName(gitPath, projectPath, environment);
    }

    (string? GitPath, IReadOnlyDictionary<string, string>? Environment) FindGit(string projectPath)
    {
        if (!FileSystemProjectResolver.HasGitMarker(projectPath))
        {
            return (null, null);
        }

        var gitPath = BoundedProcess.TryFind("git", WindowsFileNames, _searchPath ?? Environment.GetEnvironmentVariable("PATH"));
        return gitPath is null ? (null, null) : (gitPath, BuildEnvironment(projectPath));
    }

    string? ReadBranchName(string gitPath, string workingDirectory, IReadOnlyDictionary<string, string> environment)
    {
        var fullRef = RunReadOnly(gitPath, workingDirectory, environment, "symbolic-ref", "--quiet", "HEAD");
        var branch = fullRef is not null && fullRef.StartsWith(HeadsPrefix, StringComparison.Ordinal)
            ? fullRef[HeadsPrefix.Length..]
            : null;
        return string.IsNullOrWhiteSpace(branch) ? null : branch;
    }

    internal static GitChangedPaths? ParseStatus(string stdout, bool allowIncompleteTail = false)
    {
        if (stdout.Length == 0)
        {
            return allowIncompleteTail ? new GitChangedPaths([], Truncated: true) : new GitChangedPaths([]);
        }
        if (!allowIncompleteTail && stdout[^1] != '\0')
        {
            return null;
        }

        var tokens = stdout.Split('\0');
        var paths = new HashSet<string>(StringComparer.Ordinal);
        // The last element is empty after a trailing NUL, or an incomplete record when allowIncompleteTail is true.
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            var entry = tokens[i];
            if (entry.Length < 4 || entry[2] != ' ')
            {
                return null;
            }
            var path = entry[3..];
            if (HasLineBreak(path))
            {
                return null;
            }

            if (entry[0] is 'R' or 'C' || entry[1] is 'R' or 'C')
            {
                i++;
                if (i >= tokens.Length - 1)
                {
                    if (allowIncompleteTail)
                    {
                        break;
                    }
                    return null;
                }
                if (tokens[i].Length == 0 || HasLineBreak(tokens[i]))
                {
                    return null;
                }
                paths.Add(path);
                paths.Add(tokens[i]);
            }
            else
            {
                paths.Add(path);
            }
        }

        return new GitChangedPaths([.. paths.Order(StringComparer.Ordinal)], Truncated: allowIncompleteTail);
    }

    static bool HasLineBreak(string value) => value.Contains('\n') || value.Contains('\r');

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

    GitChangedPaths? ReadChangedPaths(string gitPath, string workingDirectory, IReadOnlyDictionary<string, string> environment)
    {
        try
        {
            var output = BoundedProcess.Run(
                "git",
                gitPath,
                workingDirectory,
                _timeout,
                StatusOutputLimitChars,
                BuildArguments("status", "--porcelain=v1", "-z", "-uall"),
                environment,
                ClearedEnvironment,
                Encoding.UTF8);
            return output.ExitCode == 0 ? ParseStatus(output.Stdout) : null;
        }
        catch (OutputLimitExceededException e) when (e.IsStdout)
        {
            return ParseStatus(e.PartialOutput, allowIncompleteTail: true);
        }
        catch (Exception e) when (e is Win32Exception or IOException or OperationCanceledException or InvalidOperationException)
        {
            return null;
        }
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
