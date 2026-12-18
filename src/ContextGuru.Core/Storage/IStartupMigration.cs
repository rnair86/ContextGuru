namespace ContextGuru.Core.Storage;

/// <summary>Seam for awaiting background database readiness without exposing SQLite.</summary>
public interface IStartupMigration
{
    Task Completion { get; }
}
