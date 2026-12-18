using ContextGuru.Core.Models;

namespace ContextGuru.Core.Projects;

public sealed class InvalidProjectPathException()
    : Exception("projectPath must be an absolute path to an existing folder.");

public interface IProjectResolver
{
    ProjectInfo Resolve(string? projectPath, IReadOnlyList<string> rootPaths, string serverWorkingFolder);
    bool HasGitMetadata(string projectPath);
}
