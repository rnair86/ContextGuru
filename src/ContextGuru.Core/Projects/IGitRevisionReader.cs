namespace ContextGuru.Core.Projects;

/// <summary>Repository-relative changed paths captured from Git status.</summary>
public sealed record GitChangedPaths(IReadOnlyList<string> Paths, bool Truncated = false);

/// <summary>Full commit ID, optional branch name, and optional changed paths captured from a project's Git repository.</summary>
/// <remarks>A null <see cref="ChangedPaths"/> means Git status could not be read (unknown), distinct from an empty list (clean).</remarks>
public sealed record GitRevision(string Commit, string? Branch, GitChangedPaths? ChangedPaths = null);

/// <summary>Reads the current Git revision for a resolved project folder without modifying repository state.</summary>
public interface IGitRevisionReader
{
    GitRevision? Read(string projectPath);

    /// <summary>Reads only the current branch name, or null when unavailable (no repository, detached HEAD, or read failure). Implementations should avoid work the full revision read needs, such as the changed-paths status scan.</summary>
    string? ReadBranch(string projectPath) => Read(projectPath)?.Branch;
}
