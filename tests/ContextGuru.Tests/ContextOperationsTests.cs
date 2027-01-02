using System.Text.RegularExpressions;
using ContextGuru.Core.Models;
using ContextGuru.Core.Operations;
using ContextGuru.Core.Projects;
using ContextGuru.Core.Storage;
using ContextGuru.Core.Template;

namespace ContextGuru.Tests;

public partial class ContextOperationsTests
{
    const string ValidBody = "## Goal\ng\n\n## Done\nd\n\n## Decisions\nx\n\n## Open tasks\no\n\n## Next steps\n- n\n";

    [Fact]
    public async Task Save_ValidationErrors_ReturnsErrorAndDoesNotWrite()
    {
        var store = new FakeContextStore();
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.SaveAsync("", "not valid", name: "bad name!", projectPath: "/repo");

        Assert.True(outcome.IsError);
        Assert.NotNull(outcome.ErrorMessage);
        Assert.Contains(HandoffTemplate.BadNameMessage("bad name!"), outcome.ErrorMessage, StringComparison.Ordinal);
        Assert.Empty(store.SavedRecords);
    }

    [Fact]
    public async Task Save_WithNullSummaryAndBody_ReportsEmptyValidationErrors()
    {
        var store = new FakeContextStore();
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.SaveAsync(null, null, projectPath: "/repo");

        Assert.True(outcome.IsError);
        Assert.NotNull(outcome.ErrorMessage);
        Assert.Empty(store.SavedRecords);
    }

    [Fact]
    public async Task Save_WithWhitespaceName_NormalizesToNull()
    {
        var store = new FakeContextStore();
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.SaveAsync("Summary", ValidBody, name: "   ", agent: " codex ", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.NotNull(outcome.Value);
        Assert.Null(store.LastSavedName);
        Assert.Equal("codex", store.LastSavedAgent);
    }

    [Fact]
    public async Task Save_WithValidName_NormalizesAndSaves()
    {
        var store = new FakeContextStore();
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.SaveAsync(" Summary ", ValidBody, name: " Auth-Flow ", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Equal("auth-flow", store.LastSavedName);
        Assert.Equal("Summary", store.LastSavedSummary);
    }

    [Fact]
    public async Task Save_WithAlreadyCompletedMigrationAndCancelledToken_ThrowsAndWritesNothing()
    {
        var store = new FakeContextStore();
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ops.SaveAsync("Summary", ValidBody, name: "auth", projectPath: "/repo", ct: cts.Token));

        Assert.Empty(store.SavedRecords);
    }

    [Fact]
    public async Task Remove_WithCancelledTokenDuringRootsLookup_ThrowsAndDeletesNothing()
    {
        var store = new FakeContextStore();
        store.Seed("auth", "s", ValidBody);
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ops.RemoveAsync(
                name: "auth",
                getRoots: async _ =>
                {
                    await cts.CancelAsync();
                    return ["/repo"];
                },
                ct: cts.Token));

        Assert.Single(store.SavedRecords);
    }

    [Fact]
    public async Task Operations_WhenMigrationFaults_ReturnExactErrorMessage()
    {
        var store = new FakeContextStore();
        var migration = FakeStartupMigration.Faulted(new InvalidOperationException("migration exploded"));
        var ops = new ContextOperations(store, migration, new FakeProjectResolver());

        var save = await ops.SaveAsync("s", ValidBody, projectPath: "/repo");
        var get = await ops.GetAsync(projectPath: "/repo");
        var list = await ops.ListAsync(projectPath: "/repo");
        var remove = await ops.RemoveAsync("auth", projectPath: "/repo");

        Assert.True(save.IsError);
        Assert.Equal("migration exploded", save.ErrorMessage);
        Assert.True(get.IsError);
        Assert.Equal("migration exploded", get.ErrorMessage);
        Assert.True(list.IsError);
        Assert.Equal("migration exploded", list.ErrorMessage);
        Assert.True(remove.IsError);
        Assert.Equal("migration exploded", remove.ErrorMessage);
    }

    [Fact]
    public async Task Get_Found_WrapsBodyWithRandomIdAndReturnsAgentInstructions()
    {
        var store = new FakeContextStore();
        store.Seed("auth", "summary", ValidBody);
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var first = await ops.GetAsync("auth", projectPath: "/repo");
        var second = await ops.GetAsync("auth", projectPath: "/repo");

        Assert.False(first.IsError);
        var firstFound = first.Value?.Found;
        var secondFound = second.Value?.Found;
        Assert.NotNull(firstFound);
        Assert.NotNull(secondFound);
        Assert.Equal(ContextOperations.AgentInstructions, firstFound.AgentInstructions);
        Assert.Contains("show them to the user after the summary", firstFound.AgentInstructions, StringComparison.Ordinal);
        Assert.Contains("repository has moved", firstFound.AgentInstructions, StringComparison.Ordinal);
        Assert.Contains("file_changes", firstFound.AgentInstructions, StringComparison.Ordinal);

        var firstMatch = HandoffEnvelopeRegex().Match(firstFound.WrappedBody);
        var secondMatch = HandoffEnvelopeRegex().Match(secondFound.WrappedBody);
        Assert.True(firstMatch.Success);
        Assert.True(secondMatch.Success);
        Assert.Equal(firstMatch.Groups["id"].Value, firstMatch.Groups["endId"].Value);
        Assert.Equal(ValidBody, firstMatch.Groups["body"].Value);
        Assert.NotEqual(firstMatch.Groups["id"].Value, secondMatch.Groups["id"].Value);
    }

    [Fact]
    public async Task Get_NotFound_ReturnsOkWithNullFound()
    {
        var store = new FakeContextStore();
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.GetAsync("missing", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.NotNull(outcome.Value);
        Assert.Null(outcome.Value.Found);
    }

    static string BodyOnBranch(string branch) =>
        ValidBody + HandoffTemplate.FormatGitRevision(new string('a', 40), branch);

    [Fact]
    public async Task Get_WithCurrentBranch_RanksExactMatchesNewestFirstAheadOfUnrelatedRecentWork_AndPreservesLatestReturn()
    {
        var store = new FakeContextStore();
        var t0 = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        store.Seed("older-match", "older match", BodyOnBranch("main"), t0);
        store.Seed("mid-other", "mid other", BodyOnBranch("other"), t0.AddMinutes(1));
        store.Seed("newer-match", "newer match", BodyOnBranch("main"), t0.AddMinutes(2));
        store.Seed("recent-other", "recent other", BodyOnBranch("other"), t0.AddMinutes(3));
        var git = new FakeGitRevisionReader(new GitRevision(new string('b', 40), "main"));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);

        var outcome = await ops.GetAsync(projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Equal("recent-other", outcome.Value!.Found!.Record.Name);
        Assert.Equal(["newer-match", "older-match", "mid-other"], outcome.Value.Suggestions.Select(s => s.Name));
        Assert.Equal([true, true, false], outcome.Value.Suggestions.Select(s => s.MatchesCurrentBranch));
        Assert.Equal(["main", "main", "other"], outcome.Value.Suggestions.Select(s => s.Branch));
    }

    [Fact]
    public async Task Get_WhenCurrentBranchUnavailable_FallsBackToProjectOrder()
    {
        var store = new FakeContextStore();
        var t0 = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        store.Seed("old-match", "old match", BodyOnBranch("main"), t0);
        store.Seed("mid-other", "mid other", BodyOnBranch("other"), t0.AddMinutes(1));
        store.Seed("new-match", "new match", BodyOnBranch("main"), t0.AddMinutes(2));
        var git = new FakeGitRevisionReader(new GitRevision(new string('b', 40), null));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);

        var outcome = await ops.GetAsync("old-match", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Equal("old-match", outcome.Value!.Found!.Record.Name);
        Assert.Equal(["new-match", "mid-other"], outcome.Value.Suggestions.Select(s => s.Name));
        Assert.Equal([false, false], outcome.Value.Suggestions.Select(s => s.MatchesCurrentBranch));
        Assert.Equal(["main", "other"], outcome.Value.Suggestions.Select(s => s.Branch));
    }

    [Fact]
    public async Task Get_LegacyRecordWithoutGitSection_RemainsSelectableAndAppearsAsNonMatchSuggestion()
    {
        var store = new FakeContextStore();
        var t0 = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        store.Seed("other-branch", "other branch", BodyOnBranch("other"), t0);
        store.Seed("legacy", "legacy", ValidBody, t0.AddMinutes(1));
        var git = new FakeGitRevisionReader(new GitRevision(new string('b', 40), "main"));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);

        var unnamed = await ops.GetAsync(projectPath: "/repo");
        var named = await ops.GetAsync("legacy", projectPath: "/repo");
        var other = await ops.GetAsync("other-branch", projectPath: "/repo");

        Assert.False(unnamed.IsError);
        Assert.Equal("legacy", unnamed.Value!.Found!.Record.Name);
        Assert.Equal(["other-branch"], unnamed.Value.Suggestions.Select(s => s.Name));
        Assert.False(named.IsError);
        Assert.Equal("legacy", named.Value!.Found!.Record.Name);
        Assert.False(other.IsError);
        var legacySuggestion = Assert.Single(other.Value!.Suggestions);
        Assert.Equal("legacy", legacySuggestion.Name);
        Assert.Null(legacySuggestion.Branch);
        Assert.False(legacySuggestion.MatchesCurrentBranch);
    }

    [Fact]
    public async Task Get_WithCurrentBranch_IsCaseSensitiveForExactMatches()
    {
        var store = new FakeContextStore();
        var t0 = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        store.Seed("exact", "exact", BodyOnBranch("main"), t0);
        store.Seed("case-other", "case other", BodyOnBranch("Main"), t0.AddMinutes(1));
        store.Seed("returned", "returned", BodyOnBranch("other"), t0.AddMinutes(2));
        var git = new FakeGitRevisionReader(new GitRevision(new string('b', 40), "main"));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);

        var outcome = await ops.GetAsync("returned", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Equal(["exact", "case-other"], outcome.Value!.Suggestions.Select(s => s.Name));
        Assert.Equal([true, false], outcome.Value.Suggestions.Select(s => s.MatchesCurrentBranch));
    }

    [Fact]
    public async Task Get_WithAdvancedDrift_ReportsAdvancedByTwo_AndPreservesReturnedRecord()
    {
        var store = new FakeContextStore();
        var saved = new string('a', 40);
        var head = new string('b', 40);
        store.Seed("auth", "summary", BodyOnBranch("main"));
        var drift = new GitRevisionDrift(GitDriftStatus.Advanced, saved, head, 2);
        var git = new FakeGitRevisionReader(new GitRevision(head, "main"), drift);
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);

        var outcome = await ops.GetAsync("auth", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Equal("auth", outcome.Value!.Found!.Record.Name);
        Assert.Equal(GitDriftStatus.Advanced, outcome.Value.GitDrift.Status);
        Assert.Equal(2, outcome.Value.GitDrift.AheadBy);
        Assert.Equal(saved, outcome.Value.GitDrift.SavedCommit);
        Assert.Equal(head, outcome.Value.GitDrift.CurrentCommit);
    }

    [Fact]
    public async Task Get_WithoutGitReader_ReportsUnknownDriftWithSavedCommit()
    {
        var store = new FakeContextStore();
        var saved = new string('a', 40);
        store.Seed("auth", "summary", ValidBody + HandoffTemplate.FormatGitRevision(saved, "main"));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.GetAsync("auth", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Equal(GitDriftStatus.Unknown, outcome.Value!.GitDrift.Status);
        Assert.Equal(saved, outcome.Value.GitDrift.SavedCommit);
        Assert.Null(outcome.Value.GitDrift.CurrentCommit);
        Assert.Null(outcome.Value.GitDrift.AheadBy);
    }

    [Fact]
    public async Task Get_LegacyRecord_ReportsUnknownDriftWithCurrentCommitFromReader()
    {
        var store = new FakeContextStore();
        var head = new string('b', 40);
        store.Seed("legacy", "summary", ValidBody);
        var drift = new GitRevisionDrift(GitDriftStatus.Unknown, null, head, null);
        var git = new FakeGitRevisionReader(new GitRevision(head, "main"), drift);
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);

        var outcome = await ops.GetAsync("legacy", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Equal("legacy", outcome.Value!.Found!.Record.Name);
        Assert.Equal(GitDriftStatus.Unknown, outcome.Value.GitDrift.Status);
        Assert.Null(outcome.Value.GitDrift.SavedCommit);
        Assert.Equal(head, outcome.Value.GitDrift.CurrentCommit);
    }

    [Fact]
    public async Task Get_WithFileChanges_ReportsReaderResultAndPassesBaselineAndCommit()
    {
        var store = new FakeContextStore();
        var saved = new string('a', 40);
        var body = ValidBody + HandoffTemplate.FormatGitRevision(saved, "main", new GitChangedPaths(["a.txt", "b.txt"]));
        store.Seed("auth", "summary", body);
        var expected = new GitFileChanges(
            GitFileChangesStatus.Known,
            ["a.txt"],
            ["b.txt"],
            [new GitRenamedFile("old.txt", "new.txt")],
            ["c.txt"]);
        var git = new FakeGitRevisionReader(new GitRevision(new string('b', 40), "main"), fileChanges: expected);
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);

        var outcome = await ops.GetAsync("auth", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Equal(expected, outcome.Value!.FileChanges);
        Assert.Equal("/repo", git.LastCompareFilesProjectPath);
        Assert.Equal(saved, git.LastCompareFilesSavedCommit);
        Assert.NotNull(git.LastCompareFilesBaseline);
        Assert.Equal(["a.txt", "b.txt"], git.LastCompareFilesBaseline!.Paths);
        Assert.False(git.LastCompareFilesBaseline.Truncated);
    }

    [Fact]
    public async Task Get_WithoutGitReader_ReportsUnknownFileChanges()
    {
        var store = new FakeContextStore();
        var saved = new string('a', 40);
        store.Seed("auth", "summary", ValidBody + HandoffTemplate.FormatGitRevision(saved, "main", new GitChangedPaths(["a.txt"])));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.GetAsync("auth", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Equal(GitFileChangesStatus.Unknown, outcome.Value!.FileChanges.Status);
        Assert.Empty(outcome.Value.FileChanges.Modified);
        Assert.Empty(outcome.Value.FileChanges.Deleted);
        Assert.Empty(outcome.Value.FileChanges.Renamed);
        Assert.Empty(outcome.Value.FileChanges.Uncertain);
    }

    [Fact]
    public async Task Get_WithBadName_ReturnsError()
    {
        var store = new FakeContextStore();
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.GetAsync("BAD NAME!", projectPath: "/repo");

        Assert.True(outcome.IsError);
        Assert.Equal(HandoffTemplate.BadNameMessage("bad name!"), outcome.ErrorMessage);
    }

    [Fact]
    public async Task Remove_WithoutName_ReturnsRequiredNameError()
    {
        var store = new FakeContextStore();
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.RemoveAsync("   ", projectPath: "/repo");

        Assert.True(outcome.IsError);
        Assert.Equal("A name is required to remove a context.", outcome.ErrorMessage);
    }

    [Fact]
    public async Task ResolveProject_WhenInvalidProjectPathThrown_ReturnsExactErrorMessage()
    {
        var store = new FakeContextStore();
        var resolver = new FakeProjectResolver { ThrowOnResolve = new InvalidProjectPathException() };
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), resolver);

        var outcome = await ops.ListAsync(projectPath: "relative/path");

        Assert.True(outcome.IsError);
        Assert.Equal(new InvalidProjectPathException().Message, outcome.ErrorMessage);
    }

    [Fact]
    public async Task StoreExceptions_DatabaseBusyAndSchemaTooNew_MapToErrorOutcome()
    {
        var busyStore = new FakeContextStore { ThrowOnCall = new DatabaseBusyException(new IOException("locked")) };
        var busyOps = new ContextOperations(busyStore, FakeStartupMigration.Completed(), new FakeProjectResolver());
        var busyOutcome = await busyOps.ListAsync(projectPath: "/repo");
        Assert.True(busyOutcome.IsError);
        Assert.Equal("Database busy, retry.", busyOutcome.ErrorMessage);

        var schemaStore = new FakeContextStore { ThrowOnCall = new SchemaTooNewException(99, 1) };
        var schemaOps = new ContextOperations(schemaStore, FakeStartupMigration.Completed(), new FakeProjectResolver());
        var schemaOutcome = await schemaOps.ListAsync(projectPath: "/repo");
        Assert.True(schemaOutcome.IsError);
        Assert.Equal(new SchemaTooNewException(99, 1).Message, schemaOutcome.ErrorMessage);
    }

    [Fact]
    public async Task List_UsesWorkingFolderWhenProjectPathAndRootsAreMissing()
    {
        var store = new FakeContextStore();
        store.Seed("one", "first", ValidBody);
        var resolver = new FakeProjectResolver();
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), resolver);

        var outcome = await ops.ListAsync(workingFolder: "C:\\work\\demo");

        Assert.False(outcome.IsError);
        Assert.Equal("C:\\work\\demo", resolver.LastWorkingFolder);
        Assert.Single(outcome.Value!.Items);
    }

    [Fact]
    public async Task Search_ReturnsMatchingItemsForResolvedProject()
    {
        var store = new FakeContextStore();
        store.Seed("one", "first", ValidBody + "needle");
        store.Seed("two", "second", ValidBody);
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.SearchAsync("needle", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Equal("/repo", outcome.Value!.Project.Path);
        Assert.Equal(["one"], outcome.Value.Items.Select(i => i.Name));
    }

    [Fact]
    public async Task Save_WithGitRevision_AppendsVersionedSection()
    {
        var store = new FakeContextStore();
        var commit = new string('a', 40);
        var git = new FakeGitRevisionReader(new GitRevision(commit, "main"));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);

        var outcome = await ops.SaveAsync("Summary", ValidBody, name: "auth", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Null(outcome.Value!.Warning);
        var saved = store.SavedRecords["auth"];
        Assert.Contains(HandoffTemplate.FormatGitRevision(commit, "main"), saved.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_WithDetachedHeadGitRevision_AppendsOnlyCommit()
    {
        var store = new FakeContextStore();
        var commit = new string('b', 40);
        var git = new FakeGitRevisionReader(new GitRevision(commit, null));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);

        var outcome = await ops.SaveAsync("Summary", ValidBody, name: "auth", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Null(outcome.Value!.Warning);
        var saved = store.SavedRecords["auth"];
        Assert.Contains($"- Commit: {commit}", saved.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("- Branch:", saved.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_WhenGitRevisionOverflowsMaxBodyLength_OmitsSectionWithWarning()
    {
        var store = new FakeContextStore();
        var commit = new string('c', 40);
        var git = new FakeGitRevisionReader(new GitRevision(commit, "main"));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);
        var body = ValidBody + new string('x', HandoffTemplate.MaxBodyLength - ValidBody.Length);

        var outcome = await ops.SaveAsync("Summary", body, name: "auth", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.NotNull(outcome.Value!.Warning);
        Assert.Contains("omitted", outcome.Value.Warning, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("## Git revision (v1)", store.SavedRecords["auth"].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_WhenGitRevisionFitsExactlyAtMaxBodyLength_AppendsSectionWithoutWarning()
    {
        var store = new FakeContextStore();
        var commit = new string('d', 40);
        var git = new FakeGitRevisionReader(new GitRevision(commit, "main"));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);
        var section = HandoffTemplate.FormatGitRevision(commit, "main");
        var suffixLen = $"\n\n{section}".Length;
        var body = ValidBody + new string('x', HandoffTemplate.MaxBodyLength - ValidBody.Length - suffixLen);

        var outcome = await ops.SaveAsync("Summary", body, name: "auth", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Null(outcome.Value!.Warning);
        Assert.Equal(HandoffTemplate.MaxBodyLength, store.SavedRecords["auth"].Body.Trim().Length);
        Assert.Contains(section, store.SavedRecords["auth"].Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_WhenBodyEndsWithUnclosedFence_ClosesFenceBeforeGitRevisionSection()
    {
        var store = new FakeContextStore();
        var commit = new string('e', 40);
        var git = new FakeGitRevisionReader(new GitRevision(commit, "main"));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);
        var body = ValidBody + "```text\nunclosed";

        var outcome = await ops.SaveAsync("Summary", body, name: "auth", projectPath: "/repo");

        Assert.False(outcome.IsError);
        var saved = store.SavedRecords["auth"].Body;
        Assert.Null(HandoffTemplate.OpenFence(saved));
        Assert.Contains($"```\n\n{HandoffTemplate.FormatGitRevision(commit, "main")}", saved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_WithChangedPathsExceedingRemainingBodyBudget_TruncatesPathsWithoutOmittingCommit()
    {
        var store = new FakeContextStore();
        var commit = new string('f', 40);
        var paths = Enumerable.Range(0, 20).Select(i => $"very-long-changed-path-{i:D2}.txt").ToList();
        var git = new FakeGitRevisionReader(new GitRevision(commit, "main", new GitChangedPaths(paths)));
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver(), git);
        var headerWithMarker = HandoffTemplate.FormatGitRevision(commit, "main", new GitChangedPaths([], Truncated: true));
        // Leave enough room for the header + a couple of paths + truncation marker, but not all 20 paths.
        var bodyTarget = HandoffTemplate.MaxBodyLength - headerWithMarker.Length - 2 - 80;
        var body = ValidBody + new string('x', bodyTarget - ValidBody.Length);

        var outcome = await ops.SaveAsync("Summary", body, name: "auth", projectPath: "/repo");

        Assert.False(outcome.IsError);
        Assert.Null(outcome.Value!.Warning);
        var saved = store.SavedRecords["auth"].Body;
        Assert.True(saved.Trim().Length <= HandoffTemplate.MaxBodyLength);
        Assert.Contains($"- Commit: {commit}", saved, StringComparison.Ordinal);
        Assert.Contains("  - very-long-changed-path-00.txt", saved, StringComparison.Ordinal);
        Assert.Contains("  - ... (truncated)", saved, StringComparison.Ordinal);
        Assert.DoesNotContain("  - very-long-changed-path-19.txt", saved, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_WhenCallerSuppliesReservedGitRevisionSection_ReturnsValidationError()
    {
        var store = new FakeContextStore();
        var ops = new ContextOperations(store, FakeStartupMigration.Completed(), new FakeProjectResolver());

        var outcome = await ops.SaveAsync("Summary", ValidBody + "## Git revision (v1)\n- Commit: fake\n", name: "auth", projectPath: "/repo");

        Assert.True(outcome.IsError);
        Assert.Contains("reserved", outcome.ErrorMessage, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(store.SavedRecords);
    }

    sealed class FakeGitRevisionReader(GitRevision? revision, GitRevisionDrift? drift = null, GitFileChanges? fileChanges = null) : IGitRevisionReader
    {
        public string? LastCompareFilesProjectPath { get; private set; }
        public string? LastCompareFilesSavedCommit { get; private set; }
        public GitChangedPaths? LastCompareFilesBaseline { get; private set; }

        public GitRevision? Read(string projectPath) => revision;

        public string? ReadBranch(string projectPath) => revision?.Branch;

        public GitRevisionDrift CompareToHead(string projectPath, string? savedCommit) =>
            drift ?? new GitRevisionDrift(GitDriftStatus.Unknown, savedCommit, revision?.Commit, null);

        public GitFileChanges CompareFiles(string projectPath, string? savedCommit, GitChangedPaths? savedChangedPaths)
        {
            LastCompareFilesProjectPath = projectPath;
            LastCompareFilesSavedCommit = savedCommit;
            LastCompareFilesBaseline = savedChangedPaths;
            return fileChanges ?? GitFileChanges.Unknown;
        }
    }

    [GeneratedRegex(@"^<<<HANDOFF (?<id>[0-9a-f]{8}) BEGIN>>>\n(?<body>[\s\S]*)\n<<<HANDOFF (?<endId>[0-9a-f]{8}) END>>>$")]
    private static partial Regex HandoffEnvelopeRegex();

    sealed class FakeStartupMigration(Task completion) : IStartupMigration
    {
        public Task Completion => completion;
        public static FakeStartupMigration Completed() => new(Task.CompletedTask);
        public static FakeStartupMigration Faulted(Exception ex) => new(Task.FromException(ex));
    }

    sealed class FakeProjectResolver : IProjectResolver
    {
        public Exception? ThrowOnResolve { get; init; }
        public string? LastWorkingFolder { get; private set; }

        public ProjectInfo Resolve(string? projectPath, IReadOnlyList<string> rootPaths, string serverWorkingFolder)
        {
            LastWorkingFolder = serverWorkingFolder;
            if (ThrowOnResolve is not null)
            {
                throw ThrowOnResolve;
            }
            var path = projectPath ?? (rootPaths.Count > 0 ? rootPaths[0] : serverWorkingFolder);
            var source = projectPath is not null ? ProjectSource.Argument
                : rootPaths.Count > 0 ? ProjectSource.Roots
                : ProjectSource.Cwd;
            return new ProjectInfo("repo", path, path, source, null);
        }

        public bool HasGitMetadata(string projectPath) => true;
    }

    sealed class FakeContextStore : IContextStore
    {
        static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);
        public Dictionary<string, ContextRecord> SavedRecords { get; } = [];
        public string? LastSavedName { get; private set; }
        public string? LastSavedSummary { get; private set; }
        public string? LastSavedAgent { get; private set; }
        public Exception? ThrowOnCall { get; init; }

        public void Seed(string name, string summary, string body, DateTimeOffset? updatedAt = null) =>
            SavedRecords[name] = new ContextRecord(name, summary, body, "claude", Now, updatedAt ?? Now);

        public SaveResult Save(ProjectInfo project, string? name, string summary, string body, string? sourceAgent)
        {
            if (ThrowOnCall is not null)
            {
                throw ThrowOnCall;
            }
            LastSavedName = name;
            LastSavedSummary = summary;
            LastSavedAgent = sourceAgent;
            var key = name ?? "20260102-030405";
            var existed = SavedRecords.TryGetValue(key, out var prev);
            SavedRecords[key] = new ContextRecord(key, summary, body, sourceAgent, Now, Now);
            return new SaveResult(key, existed, prev?.UpdatedAt, prev?.Summary);
        }

        public ContextRecord? GetLatest(ProjectInfo project) =>
            ThrowOnCall is not null ? throw ThrowOnCall : Ordered().FirstOrDefault();

        public ContextRecord? Get(ProjectInfo project, string name) =>
            ThrowOnCall is not null ? throw ThrowOnCall : SavedRecords.GetValueOrDefault(name);

        public IReadOnlyList<ContextListItem> List(ProjectInfo project) =>
            ThrowOnCall is not null
                ? throw ThrowOnCall
                : [.. Ordered().Select(r => new ContextListItem(r.Name, r.Summary, r.UpdatedAt, r.SourceAgent))];

        public IReadOnlyList<ContextListItem> Search(ProjectInfo project, string query) =>
            ThrowOnCall is not null
                ? throw ThrowOnCall
                : [.. Ordered()
                    .Where(r => r.Name.Contains(query, StringComparison.Ordinal)
                        || r.Summary.Contains(query, StringComparison.Ordinal)
                        || r.Body.Contains(query, StringComparison.Ordinal))
                    .Select(r => new ContextListItem(r.Name, r.Summary, r.UpdatedAt, r.SourceAgent))];

        public IReadOnlyList<ContextRecord> ListWithBodies(ProjectInfo project) =>
            ThrowOnCall is not null ? throw ThrowOnCall : Ordered();

        public IReadOnlyList<ContextHistoryItem> GetHistory(ProjectInfo project, string name) =>
            ThrowOnCall is not null ? throw ThrowOnCall : [];

        // Newest first, later-seeded first on ties, matching the real store's updated_at DESC, id DESC order.
        List<ContextRecord> Ordered() =>
            [.. SavedRecords.Values.Select((r, i) => (Record: r, Index: i))
                .OrderByDescending(x => x.Record.UpdatedAt)
                .ThenByDescending(x => x.Index)
                .Select(x => x.Record)];

        public ContextRecord? Remove(ProjectInfo project, string name)
        {
            if (ThrowOnCall is not null)
            {
                throw ThrowOnCall;
            }
            return SavedRecords.Remove(name, out var removed) ? removed : null;
        }
    }
}
