namespace ContextGuru.Core.Projects;

/// <summary>Pure project key normalization and MCP root URI parsing.</summary>
public static class ProjectKey
{
    /// <summary>The key stored with a handoff. On Windows: backslashes, no trailing separator except a drive root, lower case.</summary>
    public static string MakeKey(string realPath, bool isWindows)
    {
        if (!isWindows) return realPath;
        var key = realPath.Replace('/', '\\').TrimEnd('\\');
        if (key.Length == 2 && key[1] == ':') key += '\\';
        return key.ToLowerInvariant();
    }

    public static IReadOnlyList<string> RootPathsFromUris(IEnumerable<string> uris) =>
        [.. uris.Where(u => u.StartsWith("file:", StringComparison.OrdinalIgnoreCase) && Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.IsFile)
            .Select(u => new Uri(u).LocalPath)];
}
