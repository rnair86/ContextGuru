using System.Globalization;
using ContextGuru.Core.Storage;
using Microsoft.Data.Sqlite;

namespace ContextGuru.Infrastructure.Storage;

/// <summary>Non-mutating SQLite health checks for diagnostics.</summary>
public sealed class SqliteDatabaseDiagnostics : IDatabaseDiagnostics
{
    public DatabaseCheckResult CheckSchemaVersion(string dbPath)
    {
        if (Directory.Exists(dbPath))
        {
            return new DatabaseCheckResult("schema version: failed (database path is a directory)", false);
        }

        if (!File.Exists(dbPath))
        {
            return new DatabaseCheckResult("schema version: not created yet (created on first save)", true);
        }

        try
        {
            using var c = Migrations.Open(dbPath, SqliteOpenMode.ReadWrite);
            var version = Migrations.ReadUserVersion(c);
            var formatted = version.ToString(CultureInfo.InvariantCulture);
            return version > Migrations.Latest
                ? new DatabaseCheckResult($"schema version: {formatted} (newer than this tool)", false)
                : new DatabaseCheckResult($"schema version: {formatted}", true);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return new DatabaseCheckResult($"schema version: failed ({ex.Message})", false);
        }
    }

    public DatabaseCheckResult CheckWriteLock(string dbPath)
    {
        if (Directory.Exists(dbPath))
        {
            return new DatabaseCheckResult("write test: failed (database path is a directory)", false);
        }

        if (!File.Exists(dbPath))
        {
            return new DatabaseCheckResult("write test: skipped", true);
        }

        try
        {
            using var c = Migrations.Open(dbPath, SqliteOpenMode.ReadWrite);
            // Microsoft.Data.Sqlite issues BEGIN IMMEDIATE for BeginTransaction().
            using var tx = c.BeginTransaction();
            tx.Rollback();
            return new DatabaseCheckResult("write test: ok", true);
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            return new DatabaseCheckResult($"write test: failed ({ex.Message})", false);
        }
    }
}
