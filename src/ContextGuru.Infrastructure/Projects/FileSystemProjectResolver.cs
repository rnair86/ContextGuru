using ContextGuru.Core.Models;
using ContextGuru.Core.Projects;

namespace ContextGuru.Infrastructure.Projects;

/// <summary>Works out which project a call belongs to: the argument, the first MCP root, or the server working folder.</summary>
public sealed class FileSystemProjectResolver : IProjectResolver
{
    const string HomeWarning = "Project root is the home folder or a filesystem root, so contexts are scoped to it.";

    public ProjectInfo Resolve(string? projectPath, IReadOnlyList<string> rootPaths, string serverWorkingFolder)
    {
        string start;
        ProjectSource source;
        if (!string.IsNullOrWhiteSpace(projectPath))
        {
            start = projectPath.Trim();
            if (!Path.IsPathFullyQualified(start) || !Directory.Exists(start)) throw new InvalidProjectPathException();
            source = ProjectSource.Argument;
        }
        else if (rootPaths.Count > 0)
        {
            start = rootPaths[0];
            source = ProjectSource.Roots;
        }
        else
        {
            start = serverWorkingFolder;
            source = ProjectSource.Cwd;
        }

        var root = FindProjectRoot(ResolveRealPath(start));
        var isWindows = OperatingSystem.IsWindows();
        var key = ProjectKey.MakeKey(root, isWindows);
        var isFilesystemRoot = Path.GetPathRoot(root) == root;
        // The profile folder can be empty when the OS does not report one.
        var profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var isHome = profile.Length > 0 && key == ProjectKey.MakeKey(ResolveRealPath(profile), isWindows);
        var warning = isFilesystemRoot || isHome ? HomeWarning : null;
        // A filesystem root has no folder name, so the root path is the name.
        var name = isFilesystemRoot ? root : Path.GetFileName(root);
        return new ProjectInfo(name, root, key, source, warning);
    }

    public bool HasGitMetadata(string projectPath) => HasGitMarker(projectPath);

    internal static bool HasGitMarker(string projectPath)
    {
        var git = Path.Combine(projectPath, ".git");
        return Directory.Exists(git) || File.Exists(git);
    }

    // Resolves each segment that is a symlink or junction, so a link in a parent folder is resolved too.
    static string ResolveRealPath(string path)
    {
        var full = Path.GetFullPath(path);
        var current = Path.GetPathRoot(full)!;
        foreach (var segment in full[current.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
        {
            var next = Path.Combine(current, segment);
            // TrimEndingDirectorySeparator keeps a filesystem root such as C:\ or / intact.
            current = new DirectoryInfo(next).ResolveLinkTarget(returnFinalTarget: true) is { } target
                ? Path.TrimEndingDirectorySeparator(target.FullName)
                : next;
        }
        return current;
    }

    // Walks up to the folder holding .git (a directory, or a file for worktrees and submodules), without running git.
    static string FindProjectRoot(string start)
    {
        for (var dir = start; dir is not null; dir = Directory.GetParent(dir)?.FullName)
        {
            if (HasGitMarker(dir)) return dir;
        }
        return start;
    }
}
