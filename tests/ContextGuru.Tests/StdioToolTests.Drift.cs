using System.Text.Json;

namespace ContextGuru.Tests;

public sealed partial class StdioToolTests
{
    static string CommitDriftFile(string repo, string name, string message)
    {
        File.WriteAllText(Path.Combine(repo, name), message);
        RunGit(repo, "add", name);
        RunGit(repo, "-c", "commit.gpgsign=false", "commit", "-m", message);
        return RunGit(repo, "rev-parse", "--verify", "HEAD");
    }

    static JsonElement GitDriftOf(JsonElement getResult) => getResult.GetProperty("git_drift");

    [Fact]
    public async Task Get_AfterTwoMoreCommits_ReportsAdvancedByTwo()
    {
        var gitRepo = InitGitRepo("drift-advanced");
        var saved = RunGit(gitRepo, "rev-parse", "--verify", "HEAD");
        await Call("save_context", new() { ["summary"] = "drift test", ["body"] = Valid, ["name"] = "drift1", ["projectPath"] = gitRepo });
        CommitDriftFile(gitRepo, "second.txt", "second");
        var head = CommitDriftFile(gitRepo, "third.txt", "third");

        var result = Json(await Call("get_context", new() { ["projectPath"] = gitRepo }));

        Assert.Equal("drift1", result.GetProperty("name").GetString());
        Assert.Contains($"- Commit: {saved}", result.GetProperty("body").GetString(), StringComparison.Ordinal);
        var drift = GitDriftOf(result);
        Assert.Equal("advanced", drift.GetProperty("status").GetString());
        Assert.Equal(2, drift.GetProperty("ahead_by").GetInt32());
        Assert.Equal(saved, drift.GetProperty("saved_commit").GetString());
        Assert.Equal(head, drift.GetProperty("current_commit").GetString());
        Assert.Equal(JsonValueKind.Array, result.GetProperty("suggestions").ValueKind);
    }

    [Fact]
    public async Task Get_WithNoCommonHistory_ReportsUnknownDrift()
    {
        var gitRepo = InitGitRepo("drift-unknown");
        var saved = RunGit(gitRepo, "rev-parse", "--verify", "HEAD");
        await Call("save_context", new() { ["summary"] = "drift test", ["body"] = Valid, ["name"] = "drift1", ["projectPath"] = gitRepo });
        RunGit(gitRepo, "checkout", "--orphan", "fresh");
        RunGit(gitRepo, "rm", "-rf", ".");
        var head = CommitDriftFile(gitRepo, "root.txt", "new root");

        var result = Json(await Call("get_context", new() { ["name"] = "drift1", ["projectPath"] = gitRepo }));

        Assert.Equal("drift1", result.GetProperty("name").GetString());
        var drift = GitDriftOf(result);
        Assert.Equal("unknown", drift.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, drift.GetProperty("ahead_by").ValueKind);
        Assert.Equal(saved, drift.GetProperty("saved_commit").GetString());
        Assert.Equal(head, drift.GetProperty("current_commit").GetString());
    }

    [Fact]
    public async Task Get_EqualCommitsOnOtherBranch_ReportsUnchangedDrift()
    {
        var gitRepo = InitGitRepo("drift-unchanged");
        var saved = RunGit(gitRepo, "rev-parse", "--verify", "HEAD");
        await Call("save_context", new() { ["summary"] = "drift test", ["body"] = Valid, ["name"] = "drift1", ["projectPath"] = gitRepo });
        RunGit(gitRepo, "checkout", "-b", "other");

        var result = Json(await Call("get_context", new() { ["name"] = "drift1", ["projectPath"] = gitRepo }));

        var drift = GitDriftOf(result);
        Assert.Equal("unchanged", drift.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, drift.GetProperty("ahead_by").ValueKind);
        Assert.Equal(saved, drift.GetProperty("saved_commit").GetString());
        Assert.Equal(saved, drift.GetProperty("current_commit").GetString());
    }
}
