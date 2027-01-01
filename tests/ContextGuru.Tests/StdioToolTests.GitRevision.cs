using System.Text.Json;

namespace ContextGuru.Tests;

public sealed partial class StdioToolTests
{
    [Fact]
    public async Task SaveAndGet_OnGitBranch_PreservesFullCommitAndBranch()
    {
        var gitRepo = InitGitRepo("git-branch");
        var commit = RunGit(gitRepo, "rev-parse", "--verify", "HEAD");

        var save = Json(await Call("save_context", new() { ["summary"] = "branch test", ["body"] = Valid, ["name"] = "rev", ["projectPath"] = gitRepo }));
        Assert.Equal(JsonValueKind.Null, save.GetProperty("warning").ValueKind);

        var body = Json(await Call("get_context", new() { ["name"] = "rev", ["projectPath"] = gitRepo })).GetProperty("body").GetString()!;
        Assert.Contains("## Git revision (v1)", body, StringComparison.Ordinal);
        Assert.Contains($"- Commit: {commit}", body, StringComparison.Ordinal);
        Assert.Contains("- Branch: main", body, StringComparison.Ordinal);
        Assert.Contains("- Changed paths: none", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAndGet_WhenGitUnavailable_SucceedsWithoutMetadata()
    {
        var gitRepo = InitGitRepo("git-unavailable");
        var emptyPath = _dir.Sub("empty-path");
        Directory.CreateDirectory(emptyPath);
        await Start(env: new Dictionary<string, string> { ["PATH"] = emptyPath });

        var save = Json(await Call("save_context", new() { ["summary"] = "no git", ["body"] = Valid, ["name"] = "rev", ["projectPath"] = gitRepo }));
        Assert.Equal(JsonValueKind.Null, save.GetProperty("warning").ValueKind);

        var body = Json(await Call("get_context", new() { ["name"] = "rev", ["projectPath"] = gitRepo })).GetProperty("body").GetString()!;
        Assert.DoesNotContain("## Git revision (v1)", body, StringComparison.Ordinal);
        Assert.Contains("## Goal", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAndGet_OnDetachedHead_RecordsOnlyCommit()
    {
        var gitRepo = InitGitRepo("git-detached");
        var commit = RunGit(gitRepo, "rev-parse", "--verify", "HEAD");
        RunGit(gitRepo, "checkout", "--detach", commit);

        var save = Json(await Call("save_context", new() { ["summary"] = "detached", ["body"] = Valid, ["name"] = "rev", ["projectPath"] = gitRepo }));
        Assert.Equal(JsonValueKind.Null, save.GetProperty("warning").ValueKind);

        var body = Json(await Call("get_context", new() { ["name"] = "rev", ["projectPath"] = gitRepo })).GetProperty("body").GetString()!;
        Assert.Contains("## Git revision (v1)", body, StringComparison.Ordinal);
        Assert.Contains($"- Commit: {commit}", body, StringComparison.Ordinal);
        Assert.DoesNotContain("- Branch:", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAndGet_WhenGitRevisionOverflowsBodyLimit_OmitsMetadataWithWarning()
    {
        var gitRepo = InitGitRepo("git-overflow");
        var fullBody = Valid + new string('x', ContextGuru.Core.Template.HandoffTemplate.MaxBodyLength - Valid.Length);

        var save = Json(await Call("save_context", new() { ["summary"] = "overflow", ["body"] = fullBody, ["name"] = "rev", ["projectPath"] = gitRepo }));
        Assert.Equal(JsonValueKind.String, save.GetProperty("warning").ValueKind);
        Assert.Contains("omitted", save.GetProperty("warning").GetString(), StringComparison.OrdinalIgnoreCase);

        var body = Json(await Call("get_context", new() { ["name"] = "rev", ["projectPath"] = gitRepo })).GetProperty("body").GetString()!;
        Assert.DoesNotContain("## Git revision (v1)", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Save_WithCallerReservedGitRevisionHeading_ReturnsError()
    {
        var result = await Save(body: Valid + "## Git revision (v1)\n- Commit: fake\n");
        Assert.True(result.IsError);
        Assert.Contains("reserved", Text(result), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SaveAndGet_OnNonAsciiGitBranch_PreservesBranch()
    {
        var gitRepo = InitGitRepo("git-non-ascii");
        const string branch = "feature/\u00E9\u65E5";
        RunGit(gitRepo, "checkout", "-b", branch);
        var commit = RunGit(gitRepo, "rev-parse", "--verify", "HEAD");

        var save = Json(await Call("save_context", new() { ["summary"] = "unicode branch", ["body"] = Valid, ["name"] = "rev", ["projectPath"] = gitRepo }));
        Assert.Equal(JsonValueKind.Null, save.GetProperty("warning").ValueKind);

        var body = Json(await Call("get_context", new() { ["name"] = "rev", ["projectPath"] = gitRepo })).GetProperty("body").GetString()!;
        Assert.Contains($"- Commit: {commit}", body, StringComparison.Ordinal);
        Assert.Contains($"- Branch: {branch}", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAndGet_WhenGitDirPointsToOtherRepo_RecordsResolvedProjectCommit()
    {
        var repoA = InitGitRepo("git-repo-a");
        var repoB = InitGitRepo("git-repo-b");
        var commitA = RunGit(repoA, "rev-parse", "--verify", "HEAD");
        File.WriteAllText(Path.Combine(repoB, "extra.txt"), "different");
        RunGit(repoB, "add", "extra.txt");
        RunGit(repoB, "-c", "commit.gpgsign=false", "commit", "-m", "second");
        var commitB = RunGit(repoB, "rev-parse", "--verify", "HEAD");
        Assert.NotEqual(commitA, commitB);

        await Start(env: new Dictionary<string, string> { ["GIT_DIR"] = Path.Combine(repoB, ".git") });

        var save = Json(await Call("save_context", new() { ["summary"] = "isolated env", ["body"] = Valid, ["name"] = "rev", ["projectPath"] = repoA }));
        Assert.Equal(JsonValueKind.Null, save.GetProperty("warning").ValueKind);

        var body = Json(await Call("get_context", new() { ["name"] = "rev", ["projectPath"] = repoA })).GetProperty("body").GetString()!;
        Assert.Contains($"- Commit: {commitA}", body, StringComparison.Ordinal);
        Assert.DoesNotContain(commitB, body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAndGet_WithStagedUnstagedUntrackedRenamedAndIgnored_DeduplicatesAndTracksRenameEndpoints()
    {
        var gitRepo = InitGitRepo("git-changed-paths");
        File.WriteAllText(Path.Combine(gitRepo, ".gitignore"), "*.log\n");
        File.WriteAllText(Path.Combine(gitRepo, "old.txt"), "before rename");
        RunGit(gitRepo, "add", ".gitignore", "old.txt");
        RunGit(gitRepo, "-c", "commit.gpgsign=false", "commit", "-m", "fixture");

        File.WriteAllText(Path.Combine(gitRepo, "file.txt"), "staged");
        RunGit(gitRepo, "add", "file.txt");
        File.WriteAllText(Path.Combine(gitRepo, "file.txt"), "unstaged");
        RunGit(gitRepo, "mv", "old.txt", "new.txt");
        File.WriteAllText(Path.Combine(gitRepo, "untracked.txt"), "temp");
        File.WriteAllText(Path.Combine(gitRepo, "ignored.log"), "do-not-include");

        var save = Json(await Call("save_context", new() { ["summary"] = "changed paths", ["body"] = Valid, ["name"] = "rev", ["projectPath"] = gitRepo }));
        Assert.Equal(JsonValueKind.Null, save.GetProperty("warning").ValueKind);

        var body = Json(await Call("get_context", new() { ["name"] = "rev", ["projectPath"] = gitRepo })).GetProperty("body").GetString()!;
        Assert.Contains("- Changed paths:", body, StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(body, "  - file.txt\n"));
        Assert.Contains("  - old.txt", body, StringComparison.Ordinal);
        Assert.Contains("  - new.txt", body, StringComparison.Ordinal);
        Assert.Contains("  - untracked.txt", body, StringComparison.Ordinal);
        Assert.DoesNotContain("ignored.log", body, StringComparison.Ordinal);
        Assert.DoesNotContain("do-not-include", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAndGet_WhenGitStatusFails_ReportsUnknownRatherThanClean()
    {
        var gitRepo = InitGitRepo("git-status-failed");
        File.WriteAllText(Path.Combine(gitRepo, ".git", "index"), "not-a-valid-index");

        var save = Json(await Call("save_context", new() { ["summary"] = "status failed", ["body"] = Valid, ["name"] = "rev", ["projectPath"] = gitRepo }));
        Assert.Equal(JsonValueKind.Null, save.GetProperty("warning").ValueKind);

        var body = Json(await Call("get_context", new() { ["name"] = "rev", ["projectPath"] = gitRepo })).GetProperty("body").GetString()!;
        Assert.Contains("- Changed paths: unknown", body, StringComparison.Ordinal);
        Assert.DoesNotContain("- Changed paths: none", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveAndGet_WithSpacesAndUnicodeChangedPath_SurvivesRoundTrip()
    {
        var gitRepo = InitGitRepo("git-unicode-path");
        var relative = "docs/caf\u00E9 notes \u65E5.txt";
        var full = Path.Combine(gitRepo, "docs", "caf\u00E9 notes \u65E5.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, "hello");

        var save = Json(await Call("save_context", new() { ["summary"] = "unicode path", ["body"] = Valid, ["name"] = "rev", ["projectPath"] = gitRepo }));
        Assert.Equal(JsonValueKind.Null, save.GetProperty("warning").ValueKind);

        var body = Json(await Call("get_context", new() { ["name"] = "rev", ["projectPath"] = gitRepo })).GetProperty("body").GetString()!;
        Assert.Contains($"  - {relative}", body, StringComparison.Ordinal);
    }
}
