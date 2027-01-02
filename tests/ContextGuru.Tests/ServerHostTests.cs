using System.Globalization;
using System.Text.Json;
using ContextGuru.Core.Storage;
using ContextGuru.Infrastructure.Projects;
using ContextGuru.Infrastructure.Storage;
using Microsoft.Data.Sqlite;

namespace ContextGuru.Tests;

public class ServerHostTests
{
    static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    const string InitializeRequest =
        """{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"t","version":"1"}}}""";

    static async Task Send(ServerProcess p, string line)
    {
        await p.StandardInput.WriteLineAsync(line);
        await p.StandardInput.FlushAsync();
    }

    /// <summary>Reads the reply to InitializeRequest and checks it is the result for request id 1.</summary>
    static async Task AssertInitializeResult(ServerProcess p)
    {
        var reply = await p.ReadLineAsync(Wait);
        Assert.NotNull(reply);
        using var doc = JsonDocument.Parse(reply);
        Assert.Equal(1, doc.RootElement.GetProperty("id").GetInt32());
        Assert.True(doc.RootElement.TryGetProperty("result", out _), reply);
    }

    [Fact]
    public async Task UnknownArgument_PrintsUsageToStderr_ExitCode2()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"), args: ["bogus"]);
        var exit = await p.WaitForExitAsync();
        Assert.Equal(2, exit.ExitCode);
        Assert.Contains("Usage", exit.Stderr);
        Assert.Equal("", exit.Stdout);
    }

    [Fact]
    public async Task Server_Initializes_AndStdoutHoldsOnlyJsonRpc()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"));
        await Send(p, InitializeRequest);
        await AssertInitializeResult(p);

        // Ending stdin stops the server, so stdout is complete once it exits.
        p.StandardInput.Close();
        var exit = await p.WaitForExitAsync();
        foreach (var line in exit.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            using var doc = JsonDocument.Parse(line);
            Assert.Equal("2.0", doc.RootElement.GetProperty("jsonrpc").GetString());
        }
    }

    [Fact]
    public async Task Server_WritesLogFile_WithProcessId()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"));
        await Send(p, InitializeRequest);
        await AssertInitializeResult(p);

        // Closing stdin ends the stdio server, which then exits on its own.
        p.StandardInput.Close();
        await p.WaitForExitAsync();

        var log = Path.Combine(dir.Path, "logs", $"contextguru-{DateTime.Now:yyyyMMdd}.log");
        Assert.Contains(p.Id.ToString(CultureInfo.InvariantCulture), await File.ReadAllTextAsync(log));
    }

    [Fact]
    public async Task Server_StartedAgainstNewerSchema_StaysAlive()
    {
        using var dir = new TempDir();
        var db = Path.Combine(dir.Path, "c.db");
        using (var c = Migrations.Open(db))
        {
            using var cmd = new SqliteCommand("PRAGMA user_version=99", c);
            cmd.ExecuteNonQuery();
        }
        await using var p = ServerProcess.Start(db);
        await Send(p, InitializeRequest);
        await AssertInitializeResult(p);
        await Task.Delay(500);
        Assert.False(p.HasExited);

        // The startup migration really ran and faulted: its failure is logged.
        p.StandardInput.Close();
        var exit = await p.WaitForExitAsync();
        Assert.Contains("Migration failed", exit.Stderr);
    }

    [Fact]
    public async Task Server_WithUncreatableDatabaseFolder_StillAnswersInitialize()
    {
        using var dir = new TempDir();
        var file = Path.Combine(dir.Path, "afile");
        await File.WriteAllTextAsync(file, "x");
        // The database folder would be a path below an existing file, so it cannot be created.
        await using var p = ServerProcess.Start(Path.Combine(file, "c.db"));
        await Send(p, InitializeRequest);
        await AssertInitializeResult(p);
        await Task.Delay(500);
        Assert.False(p.HasExited);
    }

    [Fact]
    public async Task Server_IgnoresMalformedAppSettingsInWorkingFolder()
    {
        using var dir = new TempDir();
        var work = dir.Sub("work");
        await File.WriteAllTextAsync(Path.Combine(work, "appsettings.json"), "{ not json");
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"), workingFolder: work);
        await Send(p, InitializeRequest);
        await AssertInitializeResult(p);
    }

    [Fact]
    public async Task Server_IgnoresLoggingEnvOverride_NoRequestTextOnStderr()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(
            Path.Combine(dir.Path, "c.db"),
            env: new Dictionary<string, string> { ["Logging__Console__LogLevel__Default"] = "Trace" });
        await Send(p, InitializeRequest.Replace("\"capabilities\":{}", "\"capabilities\":{},\"x\":\"SECRETPAYLOAD\""));
        await AssertInitializeResult(p);
        p.StandardInput.Close();
        var exit = await p.WaitForExitAsync();
        Assert.DoesNotContain("SECRETPAYLOAD", exit.Stderr);
    }

    [Fact]
    public async Task List_WithSavedHandoffs_PrintsNewestFirstMetadataWithoutBodies_AndOnlyCurrentProject()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var other = dir.Sub("other");
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var resolver = new FileSystemProjectResolver();
        var repoProject = resolver.Resolve(null, [], repo);
        var otherProject = resolver.Resolve(null, [], other);
        var time = new FixedTimeProvider { Now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) };
        var store = new SqliteContextStore(db, time);
        store.Save(repoProject, "older-handoff", "Older summary", "OLDERBODYSECRET", null);
        time.Now = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero);
        store.Save(repoProject, "newer-handoff", "Newer summary", "NEWERBODYSECRET", "claude");
        store.Save(otherProject, "other-project-handoff", "Other summary", "OTHERBODYSECRET", "codex");

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--list"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.Equal("", exit.Stderr);
        var lines = exit.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("newer-handoff  claude  2026-01-03 04:05:06  Newer summary", lines[0]);
        Assert.Equal("older-handoff  -  2026-01-02 03:04:05  Older summary", lines[1]);
        Assert.DoesNotContain("NEWERBODYSECRET", exit.Stdout);
        Assert.DoesNotContain("OLDERBODYSECRET", exit.Stdout);
        Assert.DoesNotContain("other-project-handoff", exit.Stdout);
        Assert.DoesNotContain("OTHERBODYSECRET", exit.Stdout);
        Assert.True(exit.Stdout.IndexOf("newer-handoff", StringComparison.Ordinal) < exit.Stdout.IndexOf("older-handoff", StringComparison.Ordinal));
    }

    [Fact]
    public async Task List_WithNewerSchema_ExitsNonzeroWithErrorOnStderr()
    {
        using var dir = new TempDir();
        var db = Path.Combine(dir.Path, "c.db");
        using (var c = Migrations.Open(db))
        {
            using var cmd = new SqliteCommand("PRAGMA user_version=99", c);
            cmd.ExecuteNonQuery();
        }

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--list"], workingFolder: dir.Sub("work"));
        var exit = await p.WaitForExitAsync();

        Assert.Equal(1, exit.ExitCode);
        Assert.True(string.IsNullOrWhiteSpace(exit.Stdout), exit.Stdout);
        Assert.Contains("schema is version 99", exit.Stderr);
    }

    [Fact]
    public async Task List_WithMissingContextsTable_ExitsOneWithErrorOnStderr()
    {
        using var dir = new TempDir();
        var db = Path.Combine(dir.Path, "c.db");
        // At the latest schema version with no tables: migration is a no-op, so the store read itself fails.
        using (var c = Migrations.Open(db))
        {
            using var cmd = new SqliteCommand($"PRAGMA user_version={Migrations.Latest}", c);
            cmd.ExecuteNonQuery();
        }

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--list"], workingFolder: dir.Sub("work"));
        var exit = await p.WaitForExitAsync();

        Assert.Equal(1, exit.ExitCode);
        Assert.True(string.IsNullOrWhiteSpace(exit.Stdout), exit.Stdout);
        Assert.Contains("no such table", exit.Stderr, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task List_WithControlCharactersInStoredText_SanitizesPrintedFields()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var project = new FileSystemProjectResolver().Resolve(null, [], repo);
        var store = new SqliteContextStore(db, TimeProvider.System);
        store.Save(project, "esc\u001bhandoff", "bad\u001b[31mRED\u0007\u202E summary", "## Goal\nx", "evil\nFAKE-LINE");

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--list"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.DoesNotContain("\u001b", exit.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("\u0007", exit.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", exit.Stdout, StringComparison.Ordinal);
        var lines = exit.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var line = Assert.Single(lines);
        Assert.Contains("FAKE-LINE", line);
        Assert.Contains("RED", line);
    }

    [Fact]
    public async Task List_WithEmptyProject_ExitsZeroWithEmptyState()
    {
        using var dir = new TempDir();
        var db = Path.Combine(dir.Path, "c.db");

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--list"], workingFolder: dir.Sub("work"));
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.Contains("No handoffs found.", exit.Stdout);
    }

    [Fact]
    public async Task Show_WithName_PrintsHeaderSummaryAndDelimitedBody()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var repoProject = new FileSystemProjectResolver().Resolve(null, [], repo);
        var time = new FixedTimeProvider { Now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) };
        var store = new SqliteContextStore(db, time);
        store.Save(repoProject, "older-handoff", "Older summary", "OLDERBODYSECRET", null);
        time.Now = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero);
        store.Save(repoProject, "newer-handoff", "Newer summary", "NEWERBODYSECRET", "claude");

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--show", "older-handoff"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.Equal("", exit.Stderr);
        var lines = exit.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal("older-handoff  -  2026-01-02 03:04:05", lines[0]);
        Assert.Equal("Older summary", lines[1]);
        Assert.Matches(@"^<<<HANDOFF ([0-9a-f]+) BEGIN>>>$", lines[2]);
        Assert.Contains("OLDERBODYSECRET", exit.Stdout);
        Assert.Equal($"<<<HANDOFF {lines[2].Split(' ')[1]} END>>>", lines[^1].TrimEnd('\r'));
        Assert.DoesNotContain("NEWERBODYSECRET", exit.Stdout);
        Assert.DoesNotContain("Newer summary", exit.Stdout);
        Assert.DoesNotContain("newer-handoff", exit.Stdout);
    }

    [Fact]
    public async Task Show_WithOmittedName_PrintsLatest()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var repoProject = new FileSystemProjectResolver().Resolve(null, [], repo);
        var time = new FixedTimeProvider { Now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) };
        var store = new SqliteContextStore(db, time);
        store.Save(repoProject, "older-handoff", "Older summary", "OLDERBODYSECRET", null);
        time.Now = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero);
        store.Save(repoProject, "newer-handoff", "Newer summary", "NEWERBODYSECRET", "claude");

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--show"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.Equal("", exit.Stderr);
        var lines = exit.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal("newer-handoff  claude  2026-01-03 04:05:06", lines[0]);
        Assert.Equal("Newer summary", lines[1]);
        Assert.Contains("NEWERBODYSECRET", exit.Stdout);
        Assert.DoesNotContain("OLDERBODYSECRET", exit.Stdout);
        Assert.DoesNotContain("Older summary", exit.Stdout);
    }

    [Fact]
    public async Task Show_WithMissingName_ExitsOneWithErrorOnStderr()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var repoProject = new FileSystemProjectResolver().Resolve(null, [], repo);
        var store = new SqliteContextStore(db, TimeProvider.System);
        store.Save(repoProject, "existing-handoff", "Existing summary", "EXISTINGBODY", null);

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--show", "missing-handoff"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(1, exit.ExitCode);
        Assert.Equal("", exit.Stdout);
        Assert.Contains("No handoff named 'missing-handoff' found.", exit.Stderr);
    }

    [Fact]
    public async Task Show_WithOmittedNameAndNoHandoffs_ExitsOneWithErrorOnStderr()
    {
        using var dir = new TempDir();
        var db = Path.Combine(dir.Path, "c.db");

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--show"], workingFolder: dir.Sub("work"));
        var exit = await p.WaitForExitAsync();

        Assert.Equal(1, exit.ExitCode);
        Assert.Equal("", exit.Stdout);
        Assert.Contains("No handoffs found.", exit.Stderr);
    }

    [Fact]
    public async Task Show_WithNewerSchema_ExitsOneWithErrorOnStderr()
    {
        using var dir = new TempDir();
        var db = Path.Combine(dir.Path, "c.db");
        using (var c = Migrations.Open(db))
        {
            using var cmd = new SqliteCommand("PRAGMA user_version=99", c);
            cmd.ExecuteNonQuery();
        }

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--show"], workingFolder: dir.Sub("work"));
        var exit = await p.WaitForExitAsync();

        Assert.Equal(1, exit.ExitCode);
        Assert.True(string.IsNullOrWhiteSpace(exit.Stdout), exit.Stdout);
        Assert.Contains("schema is version 99", exit.Stderr);
    }

    [Fact]
    public async Task Show_WithControlCharacters_SanitizesSummaryAndBody()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var repoProject = new FileSystemProjectResolver().Resolve(null, [], repo);
        var time = new FixedTimeProvider { Now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) };
        var store = new SqliteContextStore(db, time);
        store.Save(repoProject, "esc\u001bhandoff", "bad\u001b[31mRED\u0007\u202E summary\nFAKE-LINE", "LINEONE\u001bX\nLINETWO\u0007Y\nTHREE\u202EZ\tTABBY", "evil\nFAKE-LINE");

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--show"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.DoesNotContain("\u001b", exit.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("\u0007", exit.Stdout, StringComparison.Ordinal);
        Assert.DoesNotContain("\u202E", exit.Stdout, StringComparison.Ordinal);
        var lines = exit.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal("esc handoff  evil FAKE-LINE  2026-01-02 03:04:05", lines[0]);
        Assert.Equal("bad [31mRED   summary FAKE-LINE", lines[1]);
        Assert.Matches(@"^<<<HANDOFF ([0-9a-f]+) BEGIN>>>$", lines[2]);
        Assert.Contains("LINEONE X", lines);
        Assert.Contains("LINETWO Y", lines);
        Assert.Contains("THREE Z\tTABBY", lines);
        Assert.Equal($"<<<HANDOFF {lines[2].Split(' ')[1]} END>>>", lines[^1].TrimEnd('\r'));
    }

    [Fact]
    public async Task Show_WithControlName_ExitsOneWithCleanStderr()
    {
        using var dir = new TempDir();
        var db = Path.Combine(dir.Path, "c.db");

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--show", "bad\u001besc-name"], workingFolder: dir.Sub("work"));
        var exit = await p.WaitForExitAsync();

        Assert.Equal(1, exit.ExitCode);
        Assert.Equal("", exit.Stdout);
        Assert.DoesNotContain("\u001b", exit.Stderr, StringComparison.Ordinal);
        Assert.Contains("bad esc-name", exit.Stderr);
    }

    [Fact]
    public async Task Search_BodyMatchOnlyInItsProject_PrintsMetadataWithoutBodies()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var other = dir.Sub("other");
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var resolver = new FileSystemProjectResolver();
        var repoProject = resolver.Resolve(null, [], repo);
        var otherProject = resolver.Resolve(null, [], other);
        var time = new FixedTimeProvider { Now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) };
        var store = new SqliteContextStore(db, time);
        store.Save(repoProject, "repo-hit", "Repo summary", "contains needle REPOSECRET", "claude");
        time.Now = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero);
        store.Save(repoProject, "repo-miss", "Other summary", "plain body", null);
        store.Save(otherProject, "other-hit", "Other summary", "contains needle OTHERSECRET", "codex");

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--search", "needle"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.Equal("", exit.Stderr);
        var lines = exit.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["repo-hit  claude  2026-01-02 03:04:05  Repo summary"], lines);
        Assert.DoesNotContain("REPOSECRET", exit.Stdout);
        Assert.DoesNotContain("OTHERSECRET", exit.Stdout);
        Assert.DoesNotContain("other-hit", exit.Stdout);
        Assert.DoesNotContain("needle", exit.Stdout);
    }

    [Fact]
    public async Task Search_PercentQuery_MatchesLiterally()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var project = new FileSystemProjectResolver().Resolve(null, [], repo);
        var time = new FixedTimeProvider { Now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) };
        var store = new SqliteContextStore(db, time);
        store.Save(project, "pct-match", "done 50% now", "plain body", null);
        time.Now = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero);
        store.Save(project, "five-hundred", "done 500 now", "plain body", null);

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--search", "50%"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.Equal("", exit.Stderr);
        var lines = exit.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["pct-match  -  2026-01-02 03:04:05  done 50% now"], lines);
    }

    [Fact]
    public async Task Search_UnderscoreQuery_MatchesLiterally()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var project = new FileSystemProjectResolver().Resolve(null, [], repo);
        var time = new FixedTimeProvider { Now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) };
        var store = new SqliteContextStore(db, time);
        store.Save(project, "under-match", "a_b value", "plain body", null);
        time.Now = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero);
        store.Save(project, "cross-miss", "axb value", "plain body", null);

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--search", "a_b"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.Equal("", exit.Stderr);
        var lines = exit.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(["under-match  -  2026-01-02 03:04:05  a_b value"], lines);
    }

    [Fact]
    public async Task Search_IsCaseSensitiveAndNewestFirst()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var project = new FileSystemProjectResolver().Resolve(null, [], repo);
        var time = new FixedTimeProvider { Now = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) };
        var store = new SqliteContextStore(db, time);
        store.Save(project, "lower-old", "needle old", "plain body", null);
        time.Now = new DateTimeOffset(2026, 1, 3, 4, 5, 6, TimeSpan.Zero);
        store.Save(project, "mixed-mid", "Needle mid", "plain body", null);
        time.Now = new DateTimeOffset(2026, 1, 4, 4, 5, 6, TimeSpan.Zero);
        store.Save(project, "needle-new", "plain summary", "plain body", "claude");

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--search", "needle"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.Equal("", exit.Stderr);
        var lines = exit.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        Assert.Equal(
            ["needle-new  claude  2026-01-04 04:05:06  plain summary", "lower-old  -  2026-01-02 03:04:05  needle old"],
            lines);
    }

    [Fact]
    public async Task Search_WithNoMatches_ExitsZeroWithEmptyState()
    {
        using var dir = new TempDir();
        var repo = dir.Sub("repo");
        Directory.CreateDirectory(Path.Combine(repo, ".git"));
        var db = Path.Combine(dir.Path, "c.db");
        Migrations.Run(db);
        var project = new FileSystemProjectResolver().Resolve(null, [], repo);
        var store = new SqliteContextStore(db, TimeProvider.System);
        store.Save(project, "existing", "Existing summary", "plain body", null);

        await using var p = ServerProcess.Start(db, args: ["handoffs", "--search", "absent"], workingFolder: repo);
        var exit = await p.WaitForExitAsync();

        Assert.Equal(0, exit.ExitCode);
        Assert.Contains("No handoffs found.", exit.Stdout);
    }

    [Fact]
    public async Task SearchWithBlankQuery_PrintsUsageToStderr_ExitCode2()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"), args: ["handoffs", "--search", "   "]);
        var exit = await p.WaitForExitAsync();
        Assert.Equal(2, exit.ExitCode);
        Assert.Contains("handoffs --search", exit.Stderr);
        Assert.Equal("", exit.Stdout);
    }

    [Fact]
    public async Task SearchWithMissingQuery_PrintsUsageToStderr_ExitCode2()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"), args: ["handoffs", "--search"]);
        var exit = await p.WaitForExitAsync();
        Assert.Equal(2, exit.ExitCode);
        Assert.Contains("handoffs --search", exit.Stderr);
        Assert.Equal("", exit.Stdout);
    }

    [Fact]
    public async Task SearchWithExtraArguments_PrintsUsageToStderr_ExitCode2()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"), args: ["handoffs", "--search", "needle", "extra"]);
        var exit = await p.WaitForExitAsync();
        Assert.Equal(2, exit.ExitCode);
        Assert.Contains("handoffs --search", exit.Stderr);
        Assert.Equal("", exit.Stdout);
    }

    [Fact]
    public async Task BareShowForm_PrintsUsageToStderr_ExitCode2()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"), args: ["show"]);
        var exit = await p.WaitForExitAsync();
        Assert.Equal(2, exit.ExitCode);
        Assert.Contains("handoffs --show", exit.Stderr);
        Assert.Equal("", exit.Stdout);
    }

    [Fact]
    public async Task ShowWithExtraArguments_PrintsUsageToStderr_ExitCode2()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"), args: ["handoffs", "--show", "some-name", "extra"]);
        var exit = await p.WaitForExitAsync();
        Assert.Equal(2, exit.ExitCode);
        Assert.Contains("handoffs --show", exit.Stderr);
        Assert.Equal("", exit.Stdout);
    }

    [Fact]
    public async Task ShowWithoutDashes_PrintsUsageToStderr_ExitCode2()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"), args: ["handoffs", "show", "some-name"]);
        var exit = await p.WaitForExitAsync();
        Assert.Equal(2, exit.ExitCode);
        Assert.Contains("handoffs --show", exit.Stderr);
        Assert.Equal("", exit.Stdout);
    }

    [Fact]
    public async Task BareListForm_PrintsUsageToStderr_ExitCode2()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"), args: ["list"]);
        var exit = await p.WaitForExitAsync();
        Assert.Equal(2, exit.ExitCode);
        Assert.Contains("handoffs --list", exit.Stderr);
        Assert.Equal("", exit.Stdout);
    }

    [Fact]
    public async Task HandoffsWithoutListFlag_PrintsUsageToStderr_ExitCode2()
    {
        using var dir = new TempDir();
        await using var p = ServerProcess.Start(Path.Combine(dir.Path, "c.db"), args: ["handoffs"]);
        var exit = await p.WaitForExitAsync();
        Assert.Equal(2, exit.ExitCode);
        Assert.Contains("handoffs --list", exit.Stderr);
        Assert.Equal("", exit.Stdout);
    }
}
