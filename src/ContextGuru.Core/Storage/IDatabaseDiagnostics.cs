namespace ContextGuru.Core.Storage;

public sealed record DatabaseCheckResult(string Line, bool Ok);

/// <summary>Seam for non-mutating database health checks used by DiagnosticsRunner.</summary>
public interface IDatabaseDiagnostics
{
    DatabaseCheckResult CheckSchemaVersion(string dbPath);
    DatabaseCheckResult CheckWriteLock(string dbPath);
}
