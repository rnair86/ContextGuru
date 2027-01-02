using System.Globalization;
using ContextGuru.Core.Models;
using ContextGuru.Core.Storage;
using Microsoft.Data.Sqlite;

namespace ContextGuru.Infrastructure.Storage;

/// <summary>Stores handoffs in SQLite. It does not migrate: callers run Migrations.Run first.</summary>
public sealed class SqliteContextStore(string dbPath, TimeProvider time) : IContextStore
{
    const string TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fff'Z'";
    const string RecordColumns = "name, summary, body, source_agent, created_at, updated_at";

    /// <summary>Returns the database path without creating any folders or files.</summary>
    public static string GetDatabasePath(string? envOverride) =>
        string.IsNullOrEmpty(envOverride)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ContextGuru", "contexts.db")
            : envOverride;

    /// <summary>Returns the database path and creates its folder. On Unix the folder is 0700 and the empty file 0600.</summary>
    public static string ResolveDatabasePath(string? envOverride)
    {
        var path = GetDatabasePath(envOverride);

        // A bare file name has an empty folder: the current folder already exists.
        var folder = Path.GetDirectoryName(path)!;
        if (folder.Length > 0)
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(folder);
            }
            else
            {
                Directory.CreateDirectory(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        if (!OperatingSystem.IsWindows())
        {
            if (!File.Exists(path))
            {
                using var _ = new FileStream(path, new FileStreamOptions
                {
                    Mode = FileMode.CreateNew,
                    Access = FileAccess.Write,
                    UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite,
                });
            }
        }
        return path;
    }

    public SaveResult Save(ProjectInfo project, string? name, string summary, string body, string? sourceAgent) =>
        ExecuteWrite((c, tx) =>
        {
            var now = time.GetUtcNow();
            var stamp = Format(now);
            var finalName = name ?? FirstFreeAutoName(c, tx, project, now);

            using var find = new SqliteCommand("SELECT summary, updated_at FROM contexts WHERE project_key = @key AND name = @name", c, tx);
            find.Parameters.AddWithValue("@key", project.Key);
            find.Parameters.AddWithValue("@name", finalName);
            string? previousSummary = null;
            DateTimeOffset? previousUpdatedAt = null;
            using (var r = find.ExecuteReader())
            {
                if (r.Read())
                {
                    previousSummary = r.GetString(0);
                    previousUpdatedAt = Parse(r.GetString(1));
                }
            }

            // Snapshot the current row before it is replaced, in the same transaction as the UPDATE below.
            if (previousSummary is not null)
            {
                using var archive = new SqliteCommand(
                    """
                    INSERT INTO context_history(context_id, revision, summary, body, source_agent, archived_at)
                    SELECT id, COALESCE((SELECT MAX(revision) FROM context_history WHERE context_id = contexts.id), 0) + 1, summary, body, source_agent, @now
                    FROM contexts WHERE project_key = @key AND name = @name
                    """, c, tx);
                archive.Parameters.AddWithValue("@key", project.Key);
                archive.Parameters.AddWithValue("@name", finalName);
                archive.Parameters.AddWithValue("@now", stamp);
                archive.ExecuteNonQuery();
            }

            // An overwrite keeps id and created_at.
            var sql = previousSummary is null
                ? "INSERT INTO contexts(project_key, project_path, project_name, name, summary, body, source_agent, created_at, updated_at) VALUES (@key, @path, @pname, @name, @summary, @body, @agent, @now, @now)"
                : "UPDATE contexts SET summary = @summary, body = @body, source_agent = @agent, updated_at = @now WHERE project_key = @key AND name = @name";
            using var write = new SqliteCommand(sql, c, tx);
            write.Parameters.AddWithValue("@key", project.Key);
            write.Parameters.AddWithValue("@path", project.Path);
            write.Parameters.AddWithValue("@pname", project.Name);
            write.Parameters.AddWithValue("@name", finalName);
            write.Parameters.AddWithValue("@summary", summary);
            write.Parameters.AddWithValue("@body", body);
            write.Parameters.AddWithValue("@agent", (object?)sourceAgent ?? DBNull.Value);
            write.Parameters.AddWithValue("@now", stamp);
            write.ExecuteNonQuery();

            return new SaveResult(finalName, previousSummary is not null, previousUpdatedAt, previousSummary);
        });

    public ContextRecord? GetLatest(ProjectInfo project) =>
        ExecuteRead(c =>
        {
            using var cmd = new SqliteCommand($"SELECT {RecordColumns} FROM contexts WHERE project_key = @key ORDER BY updated_at DESC, id DESC LIMIT 1", c);
            cmd.Parameters.AddWithValue("@key", project.Key);
            return ReadRecord(cmd);
        });

    public ContextRecord? Get(ProjectInfo project, string name) =>
        ExecuteRead(c =>
        {
            using var cmd = new SqliteCommand($"SELECT {RecordColumns} FROM contexts WHERE project_key = @key AND name = @name", c);
            cmd.Parameters.AddWithValue("@key", project.Key);
            cmd.Parameters.AddWithValue("@name", name);
            return ReadRecord(cmd);
        });

    public IReadOnlyList<ContextListItem> List(ProjectInfo project) =>
        QueryMetadata(project, "", null);

    public IReadOnlyList<ContextListItem> Search(ProjectInfo project, string query) =>
        QueryMetadata(project, " AND (instr(name, @q) > 0 OR instr(summary, @q) > 0 OR instr(body, @q) > 0)", cmd => cmd.Parameters.AddWithValue("@q", query));

    // The filter fragment is a compile-time constant at both call sites; every value stays a parameter.
    IReadOnlyList<ContextListItem> QueryMetadata(ProjectInfo project, string filter, Action<SqliteCommand>? bind) =>
        ExecuteRead(c =>
        {
            using var cmd = new SqliteCommand($"SELECT name, summary, updated_at, source_agent FROM contexts WHERE project_key = @key{filter} ORDER BY updated_at DESC, id DESC", c);
            cmd.Parameters.AddWithValue("@key", project.Key);
            bind?.Invoke(cmd);
            using var r = cmd.ExecuteReader();
            var items = new List<ContextListItem>();
            while (r.Read())
            {
                items.Add(new ContextListItem(r.GetString(0), r.GetString(1), Parse(r.GetString(2)), r.IsDBNull(3) ? null : r.GetString(3)));
            }
            return (IReadOnlyList<ContextListItem>)items;
        });

    public IReadOnlyList<ContextRecord> ListWithBodies(ProjectInfo project) =>
        ExecuteRead(c =>
        {
            using var cmd = new SqliteCommand($"SELECT {RecordColumns} FROM contexts WHERE project_key = @key ORDER BY updated_at DESC, id DESC", c);
            cmd.Parameters.AddWithValue("@key", project.Key);
            using var r = cmd.ExecuteReader();
            var records = new List<ContextRecord>();
            while (r.Read())
            {
                records.Add(ReadRecordRow(r));
            }
            return (IReadOnlyList<ContextRecord>)records;
        });

    public IReadOnlyList<ContextHistoryItem> GetHistory(ProjectInfo project, string name) =>
        ExecuteRead(c =>
        {
            using var cmd = new SqliteCommand(
                """
                SELECT h.revision, h.summary, h.body, h.source_agent, h.archived_at
                FROM context_history h JOIN contexts x ON x.id = h.context_id
                WHERE x.project_key = @key AND x.name = @name
                ORDER BY h.revision ASC
                """, c);
            cmd.Parameters.AddWithValue("@key", project.Key);
            cmd.Parameters.AddWithValue("@name", name);
            using var r = cmd.ExecuteReader();
            var items = new List<ContextHistoryItem>();
            while (r.Read())
            {
                items.Add(new ContextHistoryItem(r.GetInt32(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), Parse(r.GetString(4))));
            }
            return (IReadOnlyList<ContextHistoryItem>)items;
        });

    public ContextRecord? Remove(ProjectInfo project, string name) =>
        ExecuteWrite((c, tx) =>
        {
            using var cmd = new SqliteCommand($"DELETE FROM contexts WHERE project_key = @key AND name = @name RETURNING {RecordColumns}", c, tx);
            cmd.Parameters.AddWithValue("@key", project.Key);
            cmd.Parameters.AddWithValue("@name", name);
            return ReadRecord(cmd);
        });

    /// <summary>Runs one short write transaction. BeginTransaction takes the write lock at BEGIN.</summary>
    T ExecuteWrite<T>(Func<SqliteConnection, SqliteTransaction, T> work) =>
        ExecuteRead(c =>
        {
            using var tx = c.BeginTransaction();
            var result = work(c, tx);
            tx.Commit();
            return result;
        });

    /// <summary>Runs work on a new connection and maps busy and locked errors (codes 5 and 6) to DatabaseBusyException.</summary>
    T ExecuteRead<T>(Func<SqliteConnection, T> work)
    {
        try
        {
            using var c = Migrations.Open(dbPath);
            return work(c);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode is 5 or 6)
        {
            throw new DatabaseBusyException(ex);
        }
    }

    /// <summary>The UTC stamp as a name, then -2, -3 and so on until the name is free.</summary>
    static string FirstFreeAutoName(SqliteConnection c, SqliteTransaction tx, ProjectInfo project, DateTimeOffset now)
    {
        var baseName = now.UtcDateTime.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        using var cmd = new SqliteCommand("SELECT count(*) FROM contexts WHERE project_key = @key AND name = @name", c, tx);
        var key = cmd.Parameters.Add("@key", SqliteType.Text);
        var nameParam = cmd.Parameters.Add("@name", SqliteType.Text);
        key.Value = project.Key;
        for (var n = 1; ; n++)
        {
            var candidate = n == 1 ? baseName : $"{baseName}-{n}";
            nameParam.Value = candidate;
            if ((long)cmd.ExecuteScalar()! == 0)
            {
                return candidate;
            }
        }
    }

    static ContextRecord? ReadRecord(SqliteCommand cmd)
    {
        using var r = cmd.ExecuteReader();
        return r.Read() ? ReadRecordRow(r) : null;
    }

    static ContextRecord ReadRecordRow(SqliteDataReader r) =>
        new(r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), Parse(r.GetString(4)), Parse(r.GetString(5)));

    static string Format(DateTimeOffset t) => t.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture);

    static DateTimeOffset Parse(string s) =>
        DateTimeOffset.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
}
