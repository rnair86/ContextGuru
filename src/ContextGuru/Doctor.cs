using System.Reflection;
using ContextGuru.Core.Operations;
using ContextGuru.Infrastructure.Projects;
using ContextGuru.Infrastructure.Storage;

namespace ContextGuru;

/// <summary>Runs non-mutating environment and database diagnostics for --doctor.</summary>
public static class Doctor
{
    public static int Run(string dbPath, string workingFolder, TextWriter output) =>
        Run(dbPath, workingFolder, output, new DiagnosticsRunner(new FileSystemProjectResolver(), new SqliteDatabaseDiagnostics()));

    public static int Run(string dbPath, string workingFolder, TextWriter output, DiagnosticsRunner runner)
    {
        var report = runner.Run(ReadVersion(), dbPath, workingFolder);

        string[] lines =
        [
            $"version: {report.Version}",
            $"database path: {report.DatabasePath}",
            report.SchemaCheck.Line,
            $"project name: {report.Project.Name}",
            $"project path: {report.Project.Path}",
            $"project source: {report.Project.Source.ToString().ToLowerInvariant()}",
            $".git found: {(report.GitFound ? "yes" : "no")}",
            report.WriteCheck.Line,
        ];

        foreach (var line in lines)
        {
            output.WriteLine(line);
        }

        return report.IsHealthy ? 0 : 1;
    }

    static string ReadVersion()
    {
        var info = typeof(Doctor).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
        var plus = info.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 ? info[..plus] : info;
    }
}
