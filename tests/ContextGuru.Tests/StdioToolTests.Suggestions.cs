using System.Text.Json;

namespace ContextGuru.Tests;

public sealed partial class StdioToolTests
{
    static string[] SuggestionNames(JsonElement getResult) =>
        [.. getResult.GetProperty("suggestions").EnumerateArray().Select(s => s.GetProperty("name").GetString()!)];

    static bool[] SuggestionMatches(JsonElement getResult) =>
        [.. getResult.GetProperty("suggestions").EnumerateArray().Select(s => s.GetProperty("matches_current_branch").GetBoolean())];

    [Fact]
    public async Task Get_OnBranch_SuggestsExactBranchMatchesFirst_WithoutChangingReturnedLatest()
    {
        var gitRepo = InitGitRepo("suggest-branch");
        await Call("save_context", new() { ["summary"] = "older main", ["body"] = Valid, ["name"] = "older-match", ["projectPath"] = gitRepo });
        RunGit(gitRepo, "checkout", "-b", "other");
        await Call("save_context", new() { ["summary"] = "mid other", ["body"] = Valid, ["name"] = "mid-other", ["projectPath"] = gitRepo });
        await Call("save_context", new() { ["summary"] = "recent other", ["body"] = Valid, ["name"] = "recent-other", ["projectPath"] = gitRepo });
        RunGit(gitRepo, "checkout", "main");

        var result = Json(await Call("get_context", new() { ["projectPath"] = gitRepo }));

        Assert.True(result.GetProperty("found").GetBoolean());
        Assert.Equal("recent-other", result.GetProperty("name").GetString());
        Assert.Contains("- Branch: other", result.GetProperty("body").GetString(), StringComparison.Ordinal);
        Assert.Equal(["older-match", "mid-other"], SuggestionNames(result));
        Assert.Equal([true, false], SuggestionMatches(result));
        Assert.Equal("main", result.GetProperty("suggestions")[0].GetProperty("branch").GetString());
        Assert.Equal("other", result.GetProperty("suggestions")[1].GetProperty("branch").GetString());
        Assert.Equal("older main", result.GetProperty("suggestions")[0].GetProperty("summary").GetString());
        Assert.Equal(JsonValueKind.Null, result.GetProperty("suggestions")[0].GetProperty("source_agent").ValueKind);
        Assert.Matches(Timestamp(), result.GetProperty("suggestions")[0].GetProperty("updated_at").GetString()!);
    }

    [Fact]
    public async Task Get_OnDetachedHead_SuggestionsFallBackToProjectOrder()
    {
        var gitRepo = InitGitRepo("suggest-detached");
        var commit = RunGit(gitRepo, "rev-parse", "--verify", "HEAD");
        await Call("save_context", new() { ["summary"] = "older main", ["body"] = Valid, ["name"] = "older-match", ["projectPath"] = gitRepo });
        RunGit(gitRepo, "checkout", "-b", "other");
        await Call("save_context", new() { ["summary"] = "mid other", ["body"] = Valid, ["name"] = "mid-other", ["projectPath"] = gitRepo });
        await Call("save_context", new() { ["summary"] = "recent other", ["body"] = Valid, ["name"] = "recent-other", ["projectPath"] = gitRepo });
        RunGit(gitRepo, "checkout", "--detach", commit);

        var result = Json(await Call("get_context", new() { ["name"] = "older-match", ["projectPath"] = gitRepo }));

        Assert.Equal("older-match", result.GetProperty("name").GetString());
        Assert.Equal(["recent-other", "mid-other"], SuggestionNames(result));
        Assert.Equal([false, false], SuggestionMatches(result));
    }

    [Fact]
    public async Task Get_LegacyRecordWithoutBranch_RemainsSelectableAndSuggestedWithoutBranch()
    {
        await Save(name: "legacy", summary: "legacy");
        await Save(name: "newer", summary: "newer");

        var unnamed = Json(await Call("get_context", new() { ["projectPath"] = _repo }));
        var named = Json(await Call("get_context", new() { ["name"] = "legacy", ["projectPath"] = _repo }));

        Assert.Equal("newer", unnamed.GetProperty("name").GetString());
        Assert.Equal(["legacy"], SuggestionNames(unnamed));
        Assert.Equal(JsonValueKind.Null, unnamed.GetProperty("suggestions")[0].GetProperty("branch").ValueKind);
        Assert.False(unnamed.GetProperty("suggestions")[0].GetProperty("matches_current_branch").GetBoolean());
        Assert.Equal("legacy", named.GetProperty("name").GetString());
        Assert.Contains("## Goal", named.GetProperty("body").GetString(), StringComparison.Ordinal);
    }
}
