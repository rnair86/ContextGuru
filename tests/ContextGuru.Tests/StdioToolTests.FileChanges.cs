using System.Text.Json;

namespace ContextGuru.Tests;

public sealed partial class StdioToolTests
{
    static JsonElement FileChangesOf(JsonElement getResult) => getResult.GetProperty("file_changes");

    static string[] NamesOf(JsonElement array) =>
        [.. array.EnumerateArray().Select(e => e.GetString()!)];

    [Fact]
    public async Task Get_AfterCommittedModificationAndDeletion_ReportsFileChangesSeparately()
    {
        var gitRepo = InitGitRepo("file-changes-committed");
        CommitDriftFile(gitRepo, "keep-mod.txt", "version one with enough content");
        CommitDriftFile(gitRepo, "keep-del.txt", "version one with enough content");
        CommitDriftFile(gitRepo, "unrelated.txt", "unrelated one");
        // Dirty baseline files at save time: modify one, delete the other, still uncommitted.
        File.WriteAllText(Path.Combine(gitRepo, "keep-mod.txt"), "dirty edit");
        File.Delete(Path.Combine(gitRepo, "keep-del.txt"));
        await Call("save_context", new() { ["summary"] = "file changes test", ["body"] = Valid, ["name"] = "fc1", ["projectPath"] = gitRepo });
        // Commit the modification and the deletion, plus an unrelated change.
        File.WriteAllText(Path.Combine(gitRepo, "unrelated.txt"), "unrelated two changed");
        RunGit(gitRepo, "add", "-A");
        RunGit(gitRepo, "-c", "commit.gpgsign=false", "commit", "-m", "apply changes");

        var result = Json(await Call("get_context", new() { ["name"] = "fc1", ["projectPath"] = gitRepo }));

        Assert.Equal("fc1", result.GetProperty("name").GetString());
        Assert.Contains("## Goal", result.GetProperty("body").GetString(), StringComparison.Ordinal);
        var changes = FileChangesOf(result);
        Assert.Equal("known", changes.GetProperty("status").GetString());
        Assert.Equal(["keep-mod.txt"], NamesOf(changes.GetProperty("modified")));
        Assert.Equal(["keep-del.txt"], NamesOf(changes.GetProperty("deleted")));
        Assert.Empty(changes.GetProperty("renamed").EnumerateArray());
        Assert.Empty(changes.GetProperty("uncertain").EnumerateArray());
        var drift = GitDriftOf(result);
        Assert.Equal("advanced", drift.GetProperty("status").GetString());
    }

    [Fact]
    public async Task Get_WithUnknownBaseline_ReportsUnknownFileChanges()
    {
        var gitRepo = InitGitRepo("file-changes-unknown");
        // A corrupt index makes the save-time status unreadable, so the saved baseline is unknown.
        File.WriteAllText(Path.Combine(gitRepo, ".git", "index"), "not-a-valid-index");
        await Call("save_context", new() { ["summary"] = "file changes test", ["body"] = Valid, ["name"] = "fc1", ["projectPath"] = gitRepo });

        var result = Json(await Call("get_context", new() { ["name"] = "fc1", ["projectPath"] = gitRepo }));

        var changes = FileChangesOf(result);
        Assert.Equal("unknown", changes.GetProperty("status").GetString());
        Assert.Empty(changes.GetProperty("modified").EnumerateArray());
        Assert.Empty(changes.GetProperty("deleted").EnumerateArray());
        Assert.Empty(changes.GetProperty("renamed").EnumerateArray());
        Assert.Empty(changes.GetProperty("uncertain").EnumerateArray());
    }

    [Fact]
    public async Task Get_WithOnlyUnrelatedChanges_ReportsNoFileChangesRepeatedly()
    {
        var gitRepo = InitGitRepo("file-changes-unrelated");
        File.WriteAllText(Path.Combine(gitRepo, "dirty.txt"), "dirty");
        await Call("save_context", new() { ["summary"] = "file changes test", ["body"] = Valid, ["name"] = "fc1", ["projectPath"] = gitRepo });
        // Clean the baseline file back to its saved state, then change only unrelated paths.
        File.Delete(Path.Combine(gitRepo, "dirty.txt"));
        CommitDriftFile(gitRepo, "other.txt", "other");
        File.WriteAllText(Path.Combine(gitRepo, "file.txt"), "changed unrelated");

        var first = Json(await Call("get_context", new() { ["name"] = "fc1", ["projectPath"] = gitRepo }));
        var second = Json(await Call("get_context", new() { ["name"] = "fc1", ["projectPath"] = gitRepo }));

        foreach (var result in new[] { first, second })
        {
            var changes = FileChangesOf(result);
            Assert.Equal("known", changes.GetProperty("status").GetString());
            Assert.Empty(changes.GetProperty("modified").EnumerateArray());
            Assert.Empty(changes.GetProperty("deleted").EnumerateArray());
            Assert.Empty(changes.GetProperty("renamed").EnumerateArray());
            Assert.Empty(changes.GetProperty("uncertain").EnumerateArray());
        }
        Assert.Equal(FileChangesOf(first).GetRawText(), FileChangesOf(second).GetRawText());
    }
}
