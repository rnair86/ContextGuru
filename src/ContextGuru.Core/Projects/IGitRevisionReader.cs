namespace ContextGuru.Core.Projects;

/// <summary>Full commit ID and optional branch name captured from a project's Git repository.</summary>
public sealed record GitRevision(string Commit, string? Branch);

/// <summary>Reads the current Git revision for a resolved project folder without modifying repository state.</summary>
public interface IGitRevisionReader
{
    GitRevision? Read(string projectPath);
}
