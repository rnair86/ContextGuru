namespace ContextGuru.Core.Projects;

/// <summary>Repository-relative changed paths captured from Git status.</summary>
public sealed record GitChangedPaths(IReadOnlyList<string> Paths, bool Truncated = false);

/// <summary>Full commit ID, optional branch name, and optional changed paths captured from a project's Git repository.</summary>
/// <remarks>A null <see cref="ChangedPaths"/> means Git status could not be read (unknown), distinct from an empty list (clean).</remarks>
public sealed record GitRevision(string Commit, string? Branch, GitChangedPaths? ChangedPaths = null);

/// <summary>How the current HEAD relates to the commit a handoff was saved at.</summary>
public enum GitDriftStatus { Unchanged, Advanced, Behind, Diverged, Unknown }

/// <summary>Drift between a saved commit and current HEAD. <c>AheadBy</c> is the commit distance for Advanced and Behind, null otherwise.</summary>
public sealed record GitRevisionDrift(GitDriftStatus Status, string? SavedCommit, string? CurrentCommit, int? AheadBy);

/// <summary>Whether baseline file changes could be determined.</summary>
public enum GitFileChangesStatus { Known, Unknown }

/// <summary>A renamed file, as repository-relative paths.</summary>
public sealed record GitRenamedFile(string From, string To);

/// <summary>Changes to files recorded in a handoff's changed-paths baseline since it was saved.</summary>
public sealed record GitFileChanges(GitFileChangesStatus Status, IReadOnlyList<string> Modified, IReadOnlyList<string> Deleted, IReadOnlyList<GitRenamedFile> Renamed, IReadOnlyList<string> Uncertain)
{
    /// <summary>The comparison could not be made (missing or truncated baseline, invalid saved commit, or Git unavailable or failing); every list is empty.</summary>
    public static GitFileChanges Unknown => new(GitFileChangesStatus.Unknown, [], [], [], []);

    /// <summary>A recorded baseline with no paths; every list is empty and Git was not consulted.</summary>
    public static GitFileChanges KnownEmpty => new(GitFileChangesStatus.Known, [], [], [], []);
}

/// <summary>Reads the current Git revision for a resolved project folder without modifying repository state.</summary>
public interface IGitRevisionReader
{
    GitRevision? Read(string projectPath);

    /// <summary>Reads only the current branch name, or null when unavailable (no repository, detached HEAD, or read failure). Implementations must not do the full revision read's extra work, such as the changed-paths status scan.</summary>
    string? ReadBranch(string projectPath);

    /// <summary>Compares a saved commit with current HEAD using ancestry checks, without modifying repository state. A null or unreadable saved commit, missing history, or unavailable repository reports <see cref="GitDriftStatus.Unknown"/> with whatever commits could be read.</summary>
    GitRevisionDrift CompareToHead(string projectPath, string? savedCommit);

    /// <summary>Compares baseline paths saved with a handoff against the commit diff to HEAD and the current worktree, without modifying repository state. Unknown when the saved commit or baseline is missing, truncated, or unreadable.</summary>
    GitFileChanges CompareFiles(string projectPath, string? savedCommit, GitChangedPaths? savedChangedPaths);
}
