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
        var commit = ReadHeadCommit(gitPath, projectPath, environment);
        if (commit is null)
        {
            return null;
        }

        var branch = ReadBranchName(gitPath, projectPath, environment);
        var changedPaths = ReadChangedPaths(gitPath, projectPath, environment);
        return new GitRevision(commit, branch, changedPaths);
    }

    public GitRevisionDrift CompareToHead(string projectPath, string? savedCommit)
    {
        var (gitPath, environment) = FindGit(projectPath);
        if (gitPath is null || environment is null)
        {
            return UnknownDrift(savedCommit, null);
        }

        var head = ReadHeadCommit(gitPath, projectPath, environment);
        if (head is null || savedCommit is null || !IsFullCommitId(savedCommit))
        {
            return UnknownDrift(savedCommit, head);
        }

        var saved = savedCommit.ToLowerInvariant();
        if (string.Equals(saved, head, StringComparison.Ordinal))
        {
            return new GitRevisionDrift(GitDriftStatus.Unchanged, savedCommit, head, null);
        }

        var savedIsAncestor = IsAncestor(gitPath, projectPath, environment, saved, head);
        if (savedIsAncestor is null)
        {
            return UnknownDrift(savedCommit, head);
        }
        if (savedIsAncestor.Value)
        {
            // Strict ancestor here (equality returned above), so the count is at least 1.
            var ahead = CountCommits(gitPath, projectPath, environment, saved, head);
            return ahead is null
                ? UnknownDrift(savedCommit, head)
                : new GitRevisionDrift(GitDriftStatus.Advanced, savedCommit, head, ahead.Value);
        }

        var headIsAncestor = IsAncestor(gitPath, projectPath, environment, head, saved);
        if (headIsAncestor is null)
        {
            return UnknownDrift(savedCommit, head);
        }
        if (headIsAncestor.Value)
        {
            var behind = CountCommits(gitPath, projectPath, environment, head, saved);
            return behind is null
                ? UnknownDrift(savedCommit, head)
                : new GitRevisionDrift(GitDriftStatus.Behind, savedCommit, head, behind.Value);
        }

        // Neither commit is an ancestor: a shared merge base means the histories forked (diverged); no merge base means shared history is missing (unknown).
        var mergeBase = RunReadOnlyResult(gitPath, projectPath, environment, "merge-base", saved, head);
        var status = mergeBase.ExitCode == 0 && IsFullCommitId(mergeBase.Stdout) ? GitDriftStatus.Diverged : GitDriftStatus.Unknown;
        return new GitRevisionDrift(status, savedCommit, head, null);
    }

    static GitRevisionDrift UnknownDrift(string? savedCommit, string? currentCommit) =>
        new(GitDriftStatus.Unknown, savedCommit, currentCommit, null);

    static GitFileChanges UnknownFileChanges() =>
        new(GitFileChangesStatus.Unknown, [], [], [], []);

    public GitFileChanges CompareFiles(string projectPath, string? savedCommit, GitChangedPaths? savedChangedPaths)
    {
        if (savedCommit is null || !IsFullCommitId(savedCommit) || savedChangedPaths is null || savedChangedPaths.Truncated)
        {
            return UnknownFileChanges();
        }

        var baseline = new HashSet<string>(savedChangedPaths.Paths, StringComparer.Ordinal);
        if (baseline.Count == 0)
        {
            // Nothing was recorded at save time, so there is nothing to intersect; Git is not consulted.
            return new GitFileChanges(GitFileChangesStatus.Known, [], [], [], []);
        }

        var (gitPath, environment) = FindGit(projectPath);
        if (gitPath is null || environment is null)
        {
            return UnknownFileChanges();
        }

        var saved = savedCommit.ToLowerInvariant();
        var diff = RunBounded(gitPath, projectPath, environment, "diff", "--name-status", "-z", "--find-renames", saved, "HEAD");
        if (diff is null)
        {
            return UnknownFileChanges();
        }

        List<string> modified = [];
        List<string> deleted = [];
        List<GitRenamedFile> renamed = [];
        var classified = new HashSet<string>(StringComparer.Ordinal);
        if (!ClassifyCommitDiff(diff, baseline, modified, deleted, renamed, classified))
        {
            return UnknownFileChanges();
        }

        var status = RunBounded(gitPath, projectPath, environment, "status", "--porcelain=v1", "-z", "-uall");
        if (status is null)
        {
            return UnknownFileChanges();
        }
        if (!ClassifyWorktree(status, baseline, classified, deleted, renamed, out var uncertain))
        {
            return UnknownFileChanges();
        }

        modified.Sort(StringComparer.Ordinal);
        deleted.Sort(StringComparer.Ordinal);
        uncertain.Sort(StringComparer.Ordinal);
        renamed.Sort((a, b) =>
        {
            var byFrom = string.CompareOrdinal(a.From, b.From);
            return byFrom != 0 ? byFrom : string.CompareOrdinal(a.To, b.To);
        });
        return new GitFileChanges(GitFileChangesStatus.Known, modified, deleted, renamed, uncertain);
    }

    string? RunBounded(string gitPath, string workingDirectory, IReadOnlyDictionary<string, string> environment, params string[] commandArgs)
    {
        try
        {
            var result = RunGitBounded(gitPath, workingDirectory, environment, StatusOutputLimitChars, commandArgs);
            return result.ExitCode == 0 ? result.Stdout : null;
        }
        catch (OutputLimitExceededException)
        {
            return null;
        }
    }

    /// <summary>Runs one bounded read-only git call. Output overflow is rethrown for the caller to handle; other failures report exit -1.</summary>
    (int ExitCode, string Stdout) RunGitBounded(string gitPath, string workingDirectory, IReadOnlyDictionary<string, string> environment, int maxOutputChars, params string[] commandArgs)
    {
        try
        {
            var output = BoundedProcess.Run(
                "git",
                gitPath,
                workingDirectory,
                _timeout,
                maxOutputChars,
                BuildArguments(commandArgs),
                environment,
                ClearedEnvironment,
                Encoding.UTF8);
            return (output.ExitCode, output.Stdout);
        }
        // Overflow (an IOException subclass) is excluded so it propagates to the caller.
        catch (Exception e) when (e is Win32Exception or (IOException and not OutputLimitExceededException) or OperationCanceledException or InvalidOperationException)
        {
            return (-1, "");
        }
    }

    static bool ClassifyCommitDiff(string stdout, HashSet<string> baseline, List<string> modified, List<string> deleted, List<GitRenamedFile> renamed, HashSet<string> classified)
    {
        if (stdout.Length == 0)
        {
            return true;
        }
        if (stdout[^1] != '\0')
        {
            return false;
        }
        var tokens = stdout.Split('\0');
        // Trailing element after the final NUL is empty.
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            var code = tokens[i];
            if (code.Length == 0 || i + 1 >= tokens.Length - 1)
            {
                return false;
            }
            var letter = code[0];
            if (letter is 'R' or 'C')
            {
                if (i + 2 >= tokens.Length - 1)
                {
                    return false;
                }
                var from = tokens[i + 1];
                var to = tokens[i + 2];
                if (from.Length == 0 || to.Length == 0 || HasLineBreak(from) || HasLineBreak(to))
                {
                    return false;
                }
                i += 2;
                if (letter == 'R')
                {
                    if (baseline.Contains(from) || baseline.Contains(to))
                    {
                        renamed.Add(new GitRenamedFile(from, to));
                        classified.Add(from);
                        classified.Add(to);
                    }
                }
                else if (baseline.Contains(to))
                {
                    // A copy leaves the source in place; only the destination is a change.
                    modified.Add(to);
                    classified.Add(to);
                }
            }
            else
            {
                var path = tokens[i + 1];
                if (path.Length == 0 || HasLineBreak(path))
                {
                    return false;
                }
                i += 1;
                switch (letter)
                {
                    case 'M':
                    case 'A':
                    case 'T':
                        if (baseline.Contains(path))
                        {
                            modified.Add(path);
                            classified.Add(path);
                        }
                        break;
                    case 'D':
                        if (baseline.Contains(path))
                        {
                            deleted.Add(path);
                            classified.Add(path);
                        }
                        break;
                    default:
                        return false;
                }
            }
        }
        return true;
    }

    static bool ClassifyWorktree(string stdout, HashSet<string> baseline, HashSet<string> classified, List<string> deleted, List<GitRenamedFile> renamed, out List<string> uncertain)
    {
        uncertain = [];
        if (stdout.Length == 0)
        {
            return true;
        }
        if (stdout[^1] != '\0')
        {
            return false;
        }
        var tokens = stdout.Split('\0');
        for (var i = 0; i < tokens.Length - 1; i++)
        {
            var entry = tokens[i];
            if (entry.Length < 4 || entry[2] != ' ')
            {
                return false;
            }
            var path = entry[3..];
            if (path.Length == 0 || HasLineBreak(path))
            {
                return false;
            }
            var x = entry[0];
            var y = entry[1];
            if (x is 'R' or 'C' || y is 'R' or 'C')
            {
                if (i + 1 >= tokens.Length - 1)
                {
                    return false;
                }
                var from = tokens[i + 1];
                if (from.Length == 0 || HasLineBreak(from))
                {
                    return false;
                }
                i += 1;
                // Porcelain rename order is destination path, then source path token.
                if (classified.Contains(from) || classified.Contains(path))
                {
                    continue;
                }
                var isCopy = x == 'C' || y == 'C';
                if (!isCopy && (baseline.Contains(from) || baseline.Contains(path)))
                {
                    renamed.Add(new GitRenamedFile(from, path));
                    classified.Add(from);
                    classified.Add(path);
                }
                else if (isCopy && baseline.Contains(path))
                {
                    // A copy leaves the source in place; only the destination is a change.
                    uncertain.Add(path);
                    classified.Add(path);
                }
                continue;
            }
            if (classified.Contains(path) || !baseline.Contains(path))
            {
                continue;
            }
            if (x == 'D' || y == 'D')
            {
                deleted.Add(path);
                classified.Add(path);
            }
            else
            {
                uncertain.Add(path);
                classified.Add(path);
            }
        }
        return true;
    }

    string? ReadHeadCommit(string gitPath, string workingDirectory, IReadOnlyDictionary<string, string> environment)
    {
        var commit = RunReadOnly(gitPath, workingDirectory, environment, "rev-parse", "--verify", "HEAD");
        return commit is not null && IsFullCommitId(commit) ? commit : null;
    }

    /// <summary>True when <paramref name="ancestor"/> is an ancestor of <paramref name="descendant"/>, false when it is not, null when Git cannot answer (for example a missing object).</summary>
    bool? IsAncestor(string gitPath, string workingDirectory, IReadOnlyDictionary<string, string> environment, string ancestor, string descendant)
    {
        var result = RunReadOnlyResult(gitPath, workingDirectory, environment, "merge-base", "--is-ancestor", ancestor, descendant);
        return result.ExitCode switch { 0 => true, 1 => false, _ => null };
    }

    int? CountCommits(string gitPath, string workingDirectory, IReadOnlyDictionary<string, string> environment, string from, string to)
    {
        var result = RunReadOnlyResult(gitPath, workingDirectory, environment, "rev-list", "--count", $"{from}..{to}");
        return result.ExitCode == 0 && int.TryParse(result.Stdout, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var count) && count >= 0
            ? count
            : null;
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
            var result = RunGitBounded(gitPath, workingDirectory, environment, StatusOutputLimitChars, "status", "--porcelain=v1", "-z", "-uall");
            return result.ExitCode == 0 ? ParseStatus(result.Stdout) : null;
        }
        catch (OutputLimitExceededException e) when (e.IsStdout)
        {
            return ParseStatus(e.PartialOutput, allowIncompleteTail: true);
        }
        catch (OutputLimitExceededException)
        {
            return null;
        }
    }

    string? RunReadOnly(string gitPath, string workingDirectory, IReadOnlyDictionary<string, string> environment, params string[] commandArgs)
    {
        var result = RunReadOnlyResult(gitPath, workingDirectory, environment, commandArgs);
        return result.ExitCode == 0 ? result.Stdout : null;
    }

    (int ExitCode, string Stdout) RunReadOnlyResult(string gitPath, string workingDirectory, IReadOnlyDictionary<string, string> environment, params string[] commandArgs)
    {
        try
        {
            var result = RunGitBounded(gitPath, workingDirectory, environment, MaxOutputChars, commandArgs);
            return (result.ExitCode, result.Stdout.Trim());
        }
        catch (OutputLimitExceededException)
        {
            return (-1, "");
        }
    }
}
