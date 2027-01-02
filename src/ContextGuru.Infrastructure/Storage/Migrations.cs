using ContextGuru.Core.Storage;
using Microsoft.Data.Sqlite;

namespace ContextGuru.Infrastructure.Storage;

/// <summary>Opens the database and brings its schema up to date, tracked in PRAGMA user_version.</summary>
public static class Migrations
{
    // Index i holds migration i + 1. Add the next migration as one more entry.
    static readonly string[] Steps =
    [
        """
        CREATE TABLE contexts(
          id INTEGER PRIMARY KEY,
          project_key TEXT NOT NULL,
          project_path TEXT NOT NULL,
          project_name TEXT NOT NULL,
          name TEXT NOT NULL,
          summary TEXT NOT NULL,
          body TEXT NOT NULL,
          source_agent TEXT,
          created_at TEXT NOT NULL,
          updated_at TEXT NOT NULL,
          UNIQUE(project_key, name)
        );
        CREATE INDEX contexts_latest ON contexts(project_key, updated_at DESC, id DESC);
        """,
        """
        CREATE TABLE context_history(
          id INTEGER PRIMARY KEY,
          context_id INTEGER NOT NULL REFERENCES contexts(id) ON DELETE CASCADE,
          revision INTEGER NOT NULL,
          summary TEXT NOT NULL,
          body TEXT NOT NULL,
          source_agent TEXT,
          archived_at TEXT NOT NULL,
          UNIQUE(context_id, revision)
        );
        """,
    ];

    public static int Latest => Steps.Length;

    /// <summary>Opens a new unpooled connection. A fresh connection has busy_timeout 0, so it is set here.</summary>
    public static SqliteConnection Open(string dbPath, SqliteOpenMode mode = SqliteOpenMode.ReadWriteCreate)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = mode, Pooling = false, DefaultTimeout = 5 };
        var c = new SqliteConnection(builder.ConnectionString);
        c.Open();
        Exec(c, "PRAGMA busy_timeout=5000");

        // SQLite ignores foreign keys unless enabled per connection; history cascade depends on it.
        Exec(c, "PRAGMA foreign_keys=ON");
        return c;
    }

    public static void Run(string dbPath)
    {
        using var c = Open(dbPath);

        // First open: WAL is stored in the file, so it is set once, outside the transaction.
        if (ReadUserVersion(c) == 0)
        {
            using var wal = new SqliteCommand("PRAGMA journal_mode=WAL", c);
            var mode = (string)wal.ExecuteScalar()!;
            if (!string.Equals(mode, "wal", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Could not enable WAL, journal mode is '{mode}'. The database must be on a local disk.");
            }
        }

        // BeginTransaction issues BEGIN IMMEDIATE, so a second starter waits here and then finds nothing to do.
        using var tx = c.BeginTransaction();
        var found = ReadUserVersion(c, tx);
        if (found > Latest)
        {
            throw new SchemaTooNewException(found, Latest);
        }
        for (var v = found; v < Latest; v++)
        {
            Exec(c, Steps[v], tx);
        }
        if (found < Latest)
        {
            Exec(c, $"PRAGMA user_version={Latest}", tx);
        }
        tx.Commit();
    }

    public static int ReadUserVersion(SqliteConnection c, SqliteTransaction? tx = null)
    {
        using var cmd = new SqliteCommand("PRAGMA user_version", c, tx);
        return Convert.ToInt32(cmd.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    static void Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = new SqliteCommand(sql, c, tx);
        cmd.ExecuteNonQuery();
    }
}
