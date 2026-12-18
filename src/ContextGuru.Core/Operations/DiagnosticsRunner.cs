using ContextGuru.Core.Models;
using ContextGuru.Core.Projects;
using ContextGuru.Core.Storage;

namespace ContextGuru.Core.Operations;

public sealed record DiagnosticsReport(
    string Version,
    string DatabasePath,
    DatabaseCheckResult SchemaCheck,
    ProjectInfo Project,
    bool GitFound,
    DatabaseCheckResult WriteCheck,
    bool IsHealthy);

/// <summary>Coordinates non-mutating environment and database health checks.</summary>
public sealed class DiagnosticsRunner(IProjectResolver projectResolver, IDatabaseDiagnostics databaseDiagnostics)
{
    public DiagnosticsReport Run(string version, string dbPath, string workingFolder)
    {
        var project = projectResolver.Resolve(null, [], workingFolder);
        var gitFound = projectResolver.HasGitMetadata(project.Path);
        var schemaCheck = databaseDiagnostics.CheckSchemaVersion(dbPath);
        var writeCheck = databaseDiagnostics.CheckWriteLock(dbPath);
        var isHealthy = schemaCheck.Ok && writeCheck.Ok;

        return new DiagnosticsReport(version, dbPath, schemaCheck, project, gitFound, writeCheck, isHealthy);
    }
}
