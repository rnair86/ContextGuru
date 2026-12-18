using System.Reflection;
using ContextGuru.Core.Models;
using ContextGuru.Core.Projects;
using ContextGuru.Core.Storage;
using ContextGuru.Infrastructure.Storage;

namespace ContextGuru;

/// <summary>Runs non-mutating environment and database diagnostics for --doctor.</summary>
public static class Doctor
{
    public static int Run(string dbPath, string workingFolder, TextWriter output)
    {
        var diagnostics = new SqliteDatabaseDiagnostics();
        var project = ProjectResolver.Resolve(null, [], workingFolder);
        var schemaCheck = diagnostics.CheckSchemaVersion(dbPath);
        var writeCheck = diagnostics.CheckWriteLock(dbPath);

        string[] lines =
        [
            VersionLine(),
            $"database path: {dbPath}",
            schemaCheck.Line,
            $"project name: {project.Name}",
            $"project path: {project.Path}",
            $"project source: {project.Source.ToString().ToLowerInvariant()}",
            GitFoundLine(project),
            writeCheck.Line,
        ];

        foreach (var line in lines)
        {
            output.WriteLine(line);
        }

        return schemaCheck.Ok && writeCheck.Ok ? 0 : 1;
    }

    static string VersionLine()
    {
        var info = typeof(Doctor).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        var plus = info.IndexOf('+', StringComparison.Ordinal);
        var version = plus >= 0 ? info[..plus] : info;
        return $"version: {version}";
    }

    static string GitFoundLine(ProjectInfo project)
    {
        var git = Path.Combine(project.Path, ".git");
        var found = Directory.Exists(git) || File.Exists(git);
        return $".git found: {(found ? "yes" : "no")}";
    }
}
