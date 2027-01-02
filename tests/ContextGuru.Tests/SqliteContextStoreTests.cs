using System.Diagnostics;
using ContextGuru.Core.Models;
using ContextGuru.Core.Storage;
using ContextGuru.Infrastructure.Storage;
using Microsoft.Data.Sqlite;

namespace ContextGuru.Tests;

public sealed class SqliteContextStoreTests : IDisposable
{
    const string Body = "## Goal\nbody text";
    static readonly DateTimeOffset T0 = new(2026, 11, 21, 10, 0, 0, TimeSpan.Zero);
    static readonly ProjectInfo P = new("app", @"C:\work\app", "key-app", ProjectSource.Argument, null);
    static readonly ProjectInfo Q = new("other", @"C:\work\other", "key-other", ProjectSource.Argument, null);

    readonly TempDir t = new();
    readonly FixedTimeProvider time = new() { Now = T0 };
    readonly string db;
    readonly SqliteContextStore store;

    public SqliteContextStoreTests()
    {
        db = Path.Combine(t.Path, "c.db");
        Migrations.Run(db);
        store = new SqliteContextStore(db, time);
    }

    public void Dispose() => t.Dispose();

    [Fact]
    public void Save_New_InsertsAndReportsNoPrevious()
    {
        var result = store.Save(P, "auth", "sum", Body, "claude");
        Assert.Equal(new SaveResult("auth", false, null, null), result);
        var rec = store.Get(P, "auth")!;
        Assert.Equal(("sum", Body, "claude", T0, T0), (rec.Summary, rec.Body, rec.SourceAgent, rec.CreatedAt, rec.UpdatedAt));
    }

    [Fact]
    public void Save_Overwrite_KeepsIdAndCreatedAtAndReportsPrevious()
    {
        time.Now = T0;
        store.Save(P, "auth", "old summary", Body, "claude");
        long idBefore = RowId("auth");
        time.Now = T0.AddMinutes(5);
        var second = store.Save(P, "auth", "new summary", Body, "codex");
        Assert.True(second.Overwritten);
        Assert.Equal(("old summary", T0), (second.PreviousSummary, second.PreviousUpdatedAt));
        var rec = store.Get(P, "auth")!;
        Assert.Equal((T0, T0.AddMinutes(5)), (rec.CreatedAt, rec.UpdatedAt));
        Assert.Equal(("new summary", "codex"), (rec.Summary, rec.SourceAgent));
        Assert.Equal(idBefore, RowId("auth"));
    }

    [Fact]
    public void Save_Overwrite_KeepsProjectPathAndName()
    {
        store.Save(P, "auth", "s", Body, null);
        var respelled = P with { Name = "App-Renamed", Path = @"c:\WORK\APP" };
        store.Save(respelled, "auth", "s2", Body, null);
        using var c = Migrations.Open(db);
        using var cmd = new SqliteCommand("SELECT project_path, project_name, summary FROM contexts WHERE name = 'auth'", c);
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        Assert.Equal((P.Path, P.Name, "s2"), (r.GetString(0), r.GetString(1), r.GetString(2)));
    }

    [Fact]
    public void Save_AutoName_UsesUtcStampThenSuffix()
    {
        time.Now = new DateTimeOffset(2026, 11, 21, 10, 30, 5, TimeSpan.Zero);
        Assert.Equal("20261121-103005", store.Save(P, null, "s", Body, null).Name);
        Assert.Equal("20261121-103005-2", store.Save(P, null, "s", Body, null).Name);
        Assert.Equal("20261121-103005-3", store.Save(P, null, "s", Body, null).Name);
    }

    [Fact]
    public void Save_AutoName_NeverOverwritesUserNamedContext()
    {
        time.Now = new DateTimeOffset(2026, 11, 21, 10, 30, 5, TimeSpan.Zero);
        store.Save(P, "20261121-103005", "mine", Body, null);
        var auto = store.Save(P, null, "auto", Body, null);
        Assert.Equal("20261121-103005-2", auto.Name);
        Assert.False(auto.Overwritten);
        Assert.Equal("mine", store.Get(P, "20261121-103005")!.Summary);
    }

    [Fact]
    public void Save_AutoName_UsesUtcWhenOffsetGiven()
    {
        time.Now = new DateTimeOffset(2026, 11, 21, 12, 30, 5, TimeSpan.FromHours(2));
        Assert.Equal("20261121-103005", store.Save(P, null, "s", Body, null).Name);
        Assert.Equal(new DateTimeOffset(2026, 11, 21, 10, 30, 5, TimeSpan.Zero), store.Get(P, "20261121-103005")!.CreatedAt);
    }

    [Fact]
    public void Save_WhileAnotherConnectionHoldsWriteLock_ThrowsDatabaseBusy_AfterAbout5s()
    {
        using var holder = Migrations.Open(db);
        using var begin = new SqliteCommand("BEGIN IMMEDIATE", holder);
        begin.ExecuteNonQuery();
        try
        {
            var sw = Stopwatch.StartNew();
            Assert.Throws<DatabaseBusyException>(() => store.Save(P, "auth", "s", Body, null));
            Assert.True(sw.Elapsed >= TimeSpan.FromSeconds(4), $"Returned after {sw.Elapsed}");
        }
        finally
        {
            using var rollback = new SqliteCommand("ROLLBACK", holder);
            rollback.ExecuteNonQuery();
        }
    }

    [Fact]
    public void Reads_WhileAnotherConnectionHoldsExclusiveLock_ThrowDatabaseBusy()
    {
        store.Save(P, "auth", "s", Body, null);
        // In WAL, readers are not blocked by a writer. An exclusive-mode connection that has written does block them.
        using var holder = Migrations.Open(db);
        Exec(holder, "PRAGMA locking_mode=EXCLUSIVE");
        Exec(holder, "BEGIN IMMEDIATE");
        Exec(holder, "UPDATE contexts SET summary = 'x'");
        try
        {
            Assert.Throws<DatabaseBusyException>(() => store.GetLatest(P));
            Assert.Throws<DatabaseBusyException>(() => store.Get(P, "auth"));
            Assert.Throws<DatabaseBusyException>(() => store.List(P));
        }
        finally
        {
            Exec(holder, "ROLLBACK");
        }
    }

    static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = new SqliteCommand(sql, c);
        cmd.ExecuteNonQuery();
    }

    [Fact]
    public void GetLatestAndList_EqualUpdatedAt_HigherIdFirst()
    {
        time.Now = T0;
        store.Save(P, "a", "s", Body, null);
        store.Save(P, "b", "s", Body, null);
        store.Save(P, "c", "s", Body, null);
        Assert.Equal("c", store.GetLatest(P)!.Name);
        Assert.Equal(["c", "b", "a"], store.List(P).Select(i => i.Name));
    }

    [Fact]
    public void GetLatestAndList_EqualUpdatedAt_HigherIdFirst_WithoutIndex()
    {
        // The contexts_latest index already orders ties by id DESC. Dropping it proves the query itself does.
        time.Now = T0;
        store.Save(P, "a", "s", Body, null);
        store.Save(P, "b", "s", Body, null);
        store.Save(P, "c", "s", Body, null);
        using (var c = Migrations.Open(db))
        {
            Exec(c, "DROP INDEX contexts_latest");
        }
        Assert.Equal("c", store.GetLatest(P)!.Name);
        Assert.Equal(["c", "b", "a"], store.List(P).Select(i => i.Name));
    }

    [Fact]
    public void GetLatest_IgnoresNewerRowInAnotherProject()
    {
        time.Now = T0;
        store.Save(P, "mine", "s", Body, null);
        time.Now = T0.AddHours(1);
        store.Save(Q, "theirs", "s", Body, null);
        Assert.Equal("mine", store.GetLatest(P)!.Name);
        Assert.Equal("theirs", store.GetLatest(Q)!.Name);
    }

    [Fact]
    public void Save_Overwrite_ReportsPreviousUpdatedAtNotCreatedAt_AndReplacesBody()
    {
        time.Now = T0;
        store.Save(P, "auth", "s1", "old body", null);
        time.Now = T0.AddMinutes(5);
        store.Save(P, "auth", "s2", "middle body", null);
        time.Now = T0.AddMinutes(10);
        var third = store.Save(P, "auth", "s3", "new body", null);
        Assert.Equal((T0.AddMinutes(5), "s2"), (third.PreviousUpdatedAt, third.PreviousSummary));
        Assert.Equal("new body", store.Get(P, "auth")!.Body);
        using var c = Migrations.Open(db);
        using var cmd = new SqliteCommand("SELECT count(*) FROM contexts WHERE body <> 'new body'", c);
        Assert.Equal(0L, cmd.ExecuteScalar());
    }

    [Fact]
    public void Save_Overwrite_ArchivesTwoPreviousVersionsOrdered()
    {
        time.Now = T0;
        store.Save(P, "auth", "v1 summary", "v1 body", "claude");
        time.Now = T0.AddMinutes(5);
        store.Save(P, "auth", "v2 summary", "v2 body", "codex");
        time.Now = T0.AddMinutes(10);
        store.Save(P, "auth", "v3 summary", "v3 body", null);

        var history = store.GetHistory(P, "auth");
        Assert.Equal(2, history.Count);
        Assert.Equal(1, history[0].Revision);
        Assert.Equal(("v1 summary", "v1 body", "claude"), (history[0].Summary, history[0].Body, history[0].SourceAgent));
        Assert.Equal(T0.AddMinutes(5), history[0].ArchivedAt); // archived when v2 was saved
        Assert.Equal(2, history[1].Revision);
        Assert.Equal(("v2 summary", "v2 body", "codex"), (history[1].Summary, history[1].Body, history[1].SourceAgent));
        Assert.Equal(T0.AddMinutes(10), history[1].ArchivedAt); // archived when v3 was saved
    }

    [Fact]
    public void Save_Overwrite_HistoryAndCurrentAreAtomic()
    {
        // After two saves, history has one entry and current is v2.
        // After remove, history is also gone (CASCADE).
        time.Now = T0;
        store.Save(P, "auth", "v1 summary", "v1 body", null);
        time.Now = T0.AddMinutes(5);
        store.Save(P, "auth", "v2 summary", "v2 body", null);

        Assert.Single(store.GetHistory(P, "auth"));
        Assert.Equal("v2 summary", store.Get(P, "auth")!.Summary);

        // Remove cascades history
        store.Remove(P, "auth");
        Assert.Empty(store.GetHistory(P, "auth"));
    }

    [Fact]
    public void Remove_DeletesHistoryRowsFromTable()
    {
        // GetHistory joins contexts, so only a raw count proves the cascade actually ran.
        store.Save(P, "auth", "v1", "b1", null);
        store.Save(P, "auth", "v2", "b2", null);
        store.Remove(P, "auth");

        using var c = Migrations.Open(db);
        using var cmd = new SqliteCommand("SELECT count(*) FROM context_history", c);
        Assert.Equal(0L, cmd.ExecuteScalar());
    }

    [Fact]
    public void GetHistory_NewRecord_ReturnsEmpty()
    {
        store.Save(P, "auth", "s", "b", null);
        Assert.Empty(store.GetHistory(P, "auth"));
        Assert.Empty(store.GetHistory(P, "missing"));
    }

    [Fact]
    public void Save_StoresUtcMillisecondTextAndTruncatesTicks()
    {
        // 12:30:05.1239999 at +02:00 is 10:30:05.123 UTC after truncation.
        time.Now = new DateTimeOffset(2026, 11, 21, 12, 30, 5, TimeSpan.FromHours(2)).AddTicks(1239999);
        store.Save(P, "auth", "s", Body, null);
        using var c = Migrations.Open(db);
        using var cmd = new SqliteCommand("SELECT created_at, updated_at FROM contexts", c);
        using var r = cmd.ExecuteReader();
        Assert.True(r.Read());
        Assert.Equal(("2026-11-21T10:30:05.123Z", "2026-11-21T10:30:05.123Z"), (r.GetString(0), r.GetString(1)));
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z$", r.GetString(0));
    }

    [Fact]
    public void Get_FoundAndNotFound()
    {
        store.Save(P, "auth", "s", Body, null);
        Assert.NotNull(store.Get(P, "auth"));
        Assert.Null(store.Get(P, "missing"));
    }

    [Fact]
    public void SameName_InTwoProjects_StaysSeparate()
    {
        store.Save(P, "auth", "in P", Body, null);
        store.Save(Q, "auth", "in Q", Body, null);
        Assert.Equal("in P", store.Get(P, "auth")!.Summary);
        Assert.Equal("in Q", store.Get(Q, "auth")!.Summary);
        Assert.Single(store.List(P));
    }

    [Fact]
    public void GetLatest_OrdersByUpdatedAt_ThenIdDesc()
    {
        Assert.Null(store.GetLatest(P));
        time.Now = T0;
        store.Save(P, "a", "s", Body, null);
        store.Save(P, "b", "s", Body, null);
        Assert.Equal("b", store.GetLatest(P)!.Name);
        time.Now = T0.AddMinutes(1);
        store.Save(P, "a", "s2", Body, null);
        Assert.Equal("a", store.GetLatest(P)!.Name);
    }

    [Fact]
    public void List_NewestFirst_NoBody()
    {
        time.Now = T0;
        store.Save(P, "first", "s1", Body, "claude");
        time.Now = T0.AddMinutes(1);
        store.Save(P, "second", "s2", Body, null);
        var list = store.List(P);
        Assert.Equal(["second", "first"], list.Select(i => i.Name));
        Assert.Equal(new ContextListItem("first", "s1", T0, "claude"), list[1]);
        Assert.Empty(store.List(Q));
    }

    [Fact]
    public void Search_MatchesNameSummaryAndBody_NewestFirst_AndProjectScoped()
    {
        time.Now = T0;
        store.Save(P, "needle-name", "plain summary", "plain body", null);
        time.Now = T0.AddMinutes(1);
        store.Save(P, "summary-hit", "has needle here", "plain body", "claude");
        time.Now = T0.AddMinutes(2);
        store.Save(P, "body-hit", "plain summary", "contains needle here", null);
        time.Now = T0.AddMinutes(3);
        store.Save(P, "no-hit", "plain summary", "plain body", null);
        time.Now = T0.AddMinutes(4);
        store.Save(Q, "needle-other", "needle summary", "needle body", null);

        var results = store.Search(P, "needle");

        Assert.Equal(["body-hit", "summary-hit", "needle-name"], results.Select(i => i.Name));
        Assert.Equal(new ContextListItem("summary-hit", "has needle here", T0.AddMinutes(1), "claude"), results[1]);
    }

    [Fact]
    public void Search_IsCaseSensitive()
    {
        store.Save(P, "lower", "needle text", "plain", null);
        store.Save(P, "upper", "NEEDLE text", "plain", null);

        Assert.Equal(["lower"], store.Search(P, "needle").Select(i => i.Name));
        Assert.Equal(["upper"], store.Search(P, "NEEDLE").Select(i => i.Name));
        Assert.Empty(store.Search(P, "Needle"));
    }

    [Fact]
    public void Search_PercentAndUnderscore_MatchLiterally()
    {
        store.Save(P, "pct", "done 50% now", "plain", null);
        store.Save(P, "five-hundred", "done 500 now", "plain", null);
        store.Save(P, "under", "a_b value", "plain", null);
        store.Save(P, "cross", "axb value", "plain", null);

        Assert.Equal(["pct"], store.Search(P, "50%").Select(i => i.Name));
        Assert.Equal(["under"], store.Search(P, "a_b").Select(i => i.Name));
    }

    [Fact]
    public void ListWithBodies_NewestFirst_WithBodies()
    {
        time.Now = T0;
        store.Save(P, "first", "s1", Body, "claude");
        time.Now = T0.AddMinutes(1);
        store.Save(P, "second", "s2", Body + "2", null);
        time.Now = T0.AddMinutes(2);
        store.Save(P, "first", "s1-new", Body, "codex");
        store.Save(P, "tie-a", "sa", Body, null);
        store.Save(P, "tie-b", "sb", Body, null);
        // The contexts_latest index already orders ties by id DESC. Dropping it proves the query itself does.
        using (var c = Migrations.Open(db))
        {
            Exec(c, "DROP INDEX contexts_latest");
        }

        var list = store.ListWithBodies(P);

        // Same updated_at ties break by id DESC: tie-b, tie-a, then first (id 1, updated in place).
        Assert.Equal(["tie-b", "tie-a", "first", "second"], list.Select(i => i.Name));
        var first = list.Single(i => i.Name == "first");
        Assert.Equal(T0, first.CreatedAt);
        Assert.Equal(T0.AddMinutes(2), first.UpdatedAt);
        Assert.Equal("codex", first.SourceAgent);
        Assert.Equal("s1-new", first.Summary);
        Assert.Equal(Body, first.Body);
        Assert.Null(list.Single(i => i.Name == "second").SourceAgent);
        Assert.Equal(Body + "2", list.Single(i => i.Name == "second").Body);
        Assert.Empty(store.ListWithBodies(Q));
    }

    [Fact]
    public void Remove_ReturnsRecordThenNull()
    {
        store.Save(P, "auth", "s", Body, "claude");
        var removed = store.Remove(P, "auth")!;
        Assert.Equal(("auth", "s", Body, "claude"), (removed.Name, removed.Summary, removed.Body, removed.SourceAgent));
        Assert.Null(store.Remove(P, "auth"));
        Assert.Null(store.Get(P, "auth"));
    }

    [Fact]
    public void Remove_OnlyAffectsOwnProject()
    {
        store.Save(P, "auth", "s", Body, null);
        Assert.Null(store.Remove(Q, "auth"));
        Assert.NotNull(store.Get(P, "auth"));
    }

    [Fact]
    public void ResolveDatabasePath_CreatesMissingFolder()
    {
        var path = Path.Combine(t.Path, "new", "deeper", "c.db");
        Assert.Equal(path, SqliteContextStore.ResolveDatabasePath(path));
        Assert.True(Directory.Exists(Path.GetDirectoryName(path)));
    }

    [Fact]
    public void ResolveDatabasePath_BareFileName_ReturnsItUnchanged()
    {
        Assert.Equal("handoffs.db", SqliteContextStore.ResolveDatabasePath("handoffs.db"));
    }

    [Fact]
    public void ResolveDatabasePath_NewFolder_WorksEndToEnd()
    {
        var path = SqliteContextStore.ResolveDatabasePath(Path.Combine(t.Path, "x", "y", "c.db"));
        Migrations.Run(path);
        var s = new SqliteContextStore(path, time);
        s.Save(P, "auth", "s", Body, null);
        Assert.NotNull(s.Get(P, "auth"));
    }

    [Fact]
    public void ResolveDatabasePath_Null_UsesLocalAppData()
    {
        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ContextGuru", "contexts.db");
        var path = SqliteContextStore.ResolveDatabasePath(null);
        Assert.Equal(expected, path);
        Assert.EndsWith(Path.Combine("ContextGuru", "contexts.db"), path, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolveDatabasePath_Unix_FolderIs0700_FileIs0600()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var path = SqliteContextStore.ResolveDatabasePath(Path.Combine(t.Path, "data", "c.db"));
        Migrations.Run(path);
        new SqliteContextStore(path, time).Save(P, "auth", "s", Body, null);
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(Path.GetDirectoryName(path)!));
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
    }

    long RowId(string name)
    {
        using var c = Migrations.Open(db);
        using var cmd = new SqliteCommand("SELECT id FROM contexts WHERE name = @n", c);
        cmd.Parameters.AddWithValue("@n", name);
        return (long)cmd.ExecuteScalar()!;
    }
}
