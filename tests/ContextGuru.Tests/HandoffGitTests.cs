using System.Diagnostics;
using ContextGuru.Core.Projects;
using ContextGuru.Infrastructure.Projects;

namespace ContextGuru.Tests;

public sealed class HandoffGitTests : IDisposable
{
    readonly TempDir _dir = new();

    public void Dispose()
    {
        if (Directory.Exists(_dir.Path))
        {
            foreach (var file in Directory.EnumerateFiles(_dir.Path, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }
        }
        _dir.Dispose();
    }

    string InitRepo(string name = "repo")
    {
        var path = _dir.Sub(name);
        Directory.CreateDirectory(path);
        RunGit(path, "init", "-b", "main");
        RunGit(path, "config", "user.name", "ContextGuru Test");
        RunGit(path, "config", "user.email", "test@example.com");
        File.WriteAllText(Path.Combine(path, "file.txt"), "hello");
        RunGit(path, "add", "file.txt");
        RunGit(path, "-c", "commit.gpgsign=false", "commit", "-m", "initial");
        return path;
    }

    static string RunGit(string workingDirectory, params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = workingDirectory,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        info.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }
        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        Assert.True(process.WaitForExit(10_000), $"git timed out: {string.Join(' ', args)}");
        Assert.True(process.ExitCode == 0, $"git failed ({process.ExitCode}): {stderr}");
        return stdout.Trim();
    }

    [Fact]
    public void Read_OnBranch_ReturnsFullCommitAndBranch()
    {
        var repo = InitRepo();
        var expectedCommit = RunGit(repo, "rev-parse", "--verify", "HEAD");
        var reader = new HandoffGit();

        var revision = reader.Read(repo);

        Assert.NotNull(revision);
        Assert.Equal(expectedCommit, revision.Commit);
        Assert.Equal("main", revision.Branch);
    }

    [Fact]
    public void Read_OnDetachedHead_ReturnsFullCommitAndNullBranch()
    {
        var repo = InitRepo();
        var expectedCommit = RunGit(repo, "rev-parse", "--verify", "HEAD");
        RunGit(repo, "checkout", "--detach", expectedCommit);
        var reader = new HandoffGit();

        var revision = reader.Read(repo);

        Assert.NotNull(revision);
        Assert.Equal(expectedCommit, revision.Commit);
        Assert.Null(revision.Branch);
    }

    [Fact]
    public void ReadBranch_OnBranch_ReturnsBranch()
    {
        var repo = InitRepo();
        var reader = new HandoffGit();

        Assert.Equal("main", reader.ReadBranch(repo));
    }

    [Fact]
    public void ReadBranch_OnDetachedHead_ReturnsNull()
    {
        var repo = InitRepo();
        var commit = RunGit(repo, "rev-parse", "--verify", "HEAD");
        RunGit(repo, "checkout", "--detach", commit);
        var reader = new HandoffGit();

        Assert.Null(reader.ReadBranch(repo));
    }

    static string CommitNewFile(string repo, string name, string message)
    {
        File.WriteAllText(Path.Combine(repo, name), message);
        RunGit(repo, "add", name);
        RunGit(repo, "-c", "commit.gpgsign=false", "commit", "-m", message);
        return RunGit(repo, "rev-parse", "--verify", "HEAD");
    }

    [Fact]
    public void CompareToHead_TwoDescendantCommits_AdvancedByTwo()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        CommitNewFile(repo, "second.txt", "second");
        var head = CommitNewFile(repo, "third.txt", "third");
        var reader = new HandoffGit();

        var drift = reader.CompareToHead(repo, saved);

        Assert.Equal(GitDriftStatus.Advanced, drift.Status);
        Assert.Equal(2, drift.AheadBy);
        Assert.Equal(saved, drift.SavedCommit);
        Assert.Equal(head, drift.CurrentCommit);
    }

    [Fact]
    public void CompareToHead_EqualCommits_UnchangedEvenOnDifferentBranch()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        RunGit(repo, "checkout", "-b", "other");
        var reader = new HandoffGit();

        var drift = reader.CompareToHead(repo, saved);

        Assert.Equal(GitDriftStatus.Unchanged, drift.Status);
        Assert.Null(drift.AheadBy);
        Assert.Equal(saved, drift.CurrentCommit);
    }

    [Fact]
    public void CompareToHead_MissingSavedCommit_UnknownWithCurrentHead()
    {
        var repo = InitRepo();
        var head = RunGit(repo, "rev-parse", "--verify", "HEAD");
        var missing = new string('f', 40);
        var reader = new HandoffGit();

        var drift = reader.CompareToHead(repo, missing);

        Assert.Equal(GitDriftStatus.Unknown, drift.Status);
        Assert.Null(drift.AheadBy);
        Assert.Equal(missing, drift.SavedCommit);
        Assert.Equal(head, drift.CurrentCommit);
    }

    [Fact]
    public void CompareToHead_DivergedBranches_Diverged()
    {
        var repo = InitRepo();
        RunGit(repo, "checkout", "-b", "feature");
        var saved = CommitNewFile(repo, "feature.txt", "feature work");
        RunGit(repo, "checkout", "main");
        var head = CommitNewFile(repo, "main.txt", "main work");
        var reader = new HandoffGit();

        var drift = reader.CompareToHead(repo, saved);

        Assert.Equal(GitDriftStatus.Diverged, drift.Status);
        Assert.Null(drift.AheadBy);
        Assert.Equal(saved, drift.SavedCommit);
        Assert.Equal(head, drift.CurrentCommit);
    }

    [Fact]
    public void CompareToHead_HeadBehindSaved_BehindByOne()
    {
        var repo = InitRepo();
        var older = RunGit(repo, "rev-parse", "--verify", "HEAD");
        var saved = CommitNewFile(repo, "second.txt", "second");
        RunGit(repo, "checkout", "--detach", older);
        var reader = new HandoffGit();

        var drift = reader.CompareToHead(repo, saved);

        Assert.Equal(GitDriftStatus.Behind, drift.Status);
        Assert.Equal(1, drift.AheadBy);
        Assert.Equal(older, drift.CurrentCommit);
    }

    [Fact]
    public void CompareToHead_NullSavedCommit_UnknownWithCurrentHead()
    {
        var repo = InitRepo();
        var head = RunGit(repo, "rev-parse", "--verify", "HEAD");
        var reader = new HandoffGit();

        var drift = reader.CompareToHead(repo, null);

        Assert.Equal(GitDriftStatus.Unknown, drift.Status);
        Assert.Null(drift.SavedCommit);
        Assert.Equal(head, drift.CurrentCommit);
    }

    [Fact]
    public void CompareToHead_NoGitRepository_UnknownWithoutCurrent()
    {
        var plain = _dir.Sub("plain");
        Directory.CreateDirectory(plain);
        var reader = new HandoffGit();

        var drift = reader.CompareToHead(plain, new string('a', 40));

        Assert.Equal(GitDriftStatus.Unknown, drift.Status);
        Assert.Null(drift.CurrentCommit);
        Assert.Equal(new string('a', 40), drift.SavedCommit);
    }

    [Fact]
    public void CompareToHead_InvalidSavedCommit_UnknownWithoutResolvingIt()
    {
        var repo = InitRepo();
        var head = RunGit(repo, "rev-parse", "--verify", "HEAD");
        var reader = new HandoffGit();

        // "main" is a resolvable ref name pointing at HEAD; a stored commit value must be a full commit id, never resolved as a ref.
        var drift = reader.CompareToHead(repo, "main");

        Assert.Equal(GitDriftStatus.Unknown, drift.Status);
        Assert.Null(drift.AheadBy);
        Assert.Equal("main", drift.SavedCommit);
        Assert.Equal(head, drift.CurrentCommit);
    }

    [Fact]
    public void CompareFiles_CommittedModifiedAndDeleted_ClassifiedSeparatelyAndExcludesUnrelated()
    {
        var repo = InitRepo();
        CommitNewFile(repo, "a.txt", "a");
        CommitNewFile(repo, "b.txt", "b");
        CommitNewFile(repo, "unrelated.txt", "u");
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        File.WriteAllText(Path.Combine(repo, "a.txt"), "changed");
        File.Delete(Path.Combine(repo, "b.txt"));
        File.WriteAllText(Path.Combine(repo, "unrelated.txt"), "changed too");
        RunGit(repo, "add", "-A");
        RunGit(repo, "-c", "commit.gpgsign=false", "commit", "-m", "change");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["a.txt", "b.txt"]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        Assert.Equal(["a.txt"], result.Modified);
        Assert.Equal(["b.txt"], result.Deleted);
        Assert.Empty(result.Renamed);
        Assert.Empty(result.Uncertain);
    }

    [Fact]
    public void CompareFiles_CommittedRename_Reported()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        RunGit(repo, "mv", "file.txt", "moved.txt");
        RunGit(repo, "-c", "commit.gpgsign=false", "commit", "-m", "rename");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["file.txt"]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        var renamed = Assert.Single(result.Renamed);
        Assert.Equal("file.txt", renamed.From);
        Assert.Equal("moved.txt", renamed.To);
        Assert.Empty(result.Modified);
        Assert.Empty(result.Deleted);
    }

    [Fact]
    public void CompareFiles_InvalidSavedCommit_ReturnsUnknown()
    {
        var repo = InitRepo();
        var reader = new HandoffGit();
        var baseline = new GitChangedPaths(["file.txt"]);

        Assert.Equal(GitFileChangesStatus.Unknown, reader.CompareFiles(repo, "main", baseline).Status);
        Assert.Equal(GitFileChangesStatus.Unknown, reader.CompareFiles(repo, new string('f', 40), baseline).Status);
        Assert.Equal(GitFileChangesStatus.Unknown, reader.CompareFiles(repo, null, baseline).Status);
    }

    [Fact]
    public void CompareFiles_NullBaseline_ReturnsUnknown()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, null);

        Assert.Equal(GitFileChangesStatus.Unknown, result.Status);
        Assert.Empty(result.Modified);
        Assert.Empty(result.Deleted);
        Assert.Empty(result.Renamed);
        Assert.Empty(result.Uncertain);
    }

    [Fact]
    public void CompareFiles_TruncatedBaseline_ReturnsUnknown()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["file.txt"], Truncated: true));

        Assert.Equal(GitFileChangesStatus.Unknown, result.Status);
        Assert.Empty(result.Modified);
    }

    [Fact]
    public void CompareFiles_NoRepository_ReturnsUnknown()
    {
        var plain = _dir.Sub("plain");
        Directory.CreateDirectory(plain);
        var reader = new HandoffGit();

        var result = reader.CompareFiles(plain, new string('a', 40), new GitChangedPaths(["file.txt"]));

        Assert.Equal(GitFileChangesStatus.Unknown, result.Status);
    }

    [Fact]
    public void CompareFiles_WorktreeOnlyDirtyBaselinePath_IsUncertain()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        File.WriteAllText(Path.Combine(repo, "file.txt"), "dirty");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["file.txt"]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        Assert.Equal(["file.txt"], result.Uncertain);
        Assert.Empty(result.Modified);
        Assert.Empty(result.Deleted);
    }

    [Fact]
    public void CompareFiles_WorktreeDeletedBaselinePath_IsDeleted()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        File.Delete(Path.Combine(repo, "file.txt"));
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["file.txt"]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        Assert.Equal(["file.txt"], result.Deleted);
        Assert.Empty(result.Uncertain);
    }

    [Fact]
    public void CompareFiles_StagedRename_IsRenamed()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        RunGit(repo, "mv", "file.txt", "moved.txt");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["file.txt"]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        var renamed = Assert.Single(result.Renamed);
        Assert.Equal("file.txt", renamed.From);
        Assert.Equal("moved.txt", renamed.To);
        Assert.Empty(result.Uncertain);
    }

    [Fact]
    public void CompareFiles_EmptyBaseline_ReturnsKnownEmpty()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        CommitNewFile(repo, "second.txt", "second");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths([]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        Assert.Empty(result.Modified);
        Assert.Empty(result.Deleted);
        Assert.Empty(result.Renamed);
        Assert.Empty(result.Uncertain);
    }

    [Fact]
    public void CompareFiles_CommittedRenameIntoBaselinePath_Reported()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        RunGit(repo, "mv", "file.txt", "moved.txt");
        RunGit(repo, "-c", "commit.gpgsign=false", "commit", "-m", "rename");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["moved.txt"]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        var renamed = Assert.Single(result.Renamed);
        Assert.Equal("file.txt", renamed.From);
        Assert.Equal("moved.txt", renamed.To);
    }

    [Fact]
    public void CompareFiles_CommittedModifiedThenDirtied_OnlyModified()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        CommitNewFile(repo, "file.txt", "committed change");
        File.WriteAllText(Path.Combine(repo, "file.txt"), "dirty again");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["file.txt"]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        Assert.Equal(["file.txt"], result.Modified);
        Assert.Empty(result.Uncertain);
    }

    [Fact]
    public void CompareFiles_CommittedAdd_ReportedModified()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        CommitNewFile(repo, "added-later.txt", "added");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["added-later.txt"]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        Assert.Equal(["added-later.txt"], result.Modified);
    }

    [Fact]
    public void CompareFiles_EmptyBaselineWithoutRepository_ReturnsKnownEmpty()
    {
        var plain = _dir.Sub("plain-empty");
        Directory.CreateDirectory(plain);
        var reader = new HandoffGit();

        var result = reader.CompareFiles(plain, new string('a', 40), new GitChangedPaths([]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        Assert.Empty(result.Modified);
        Assert.Empty(result.Deleted);
        Assert.Empty(result.Renamed);
        Assert.Empty(result.Uncertain);
    }

    [Fact]
    public void CompareFiles_CommittedCopy_ReportsDestinationModifiedNotRenamed()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        RunGit(repo, "config", "diff.renames", "copies");
        File.Copy(Path.Combine(repo, "file.txt"), Path.Combine(repo, "copy.txt"));
        RunGit(repo, "add", "copy.txt");
        RunGit(repo, "-c", "commit.gpgsign=false", "commit", "-m", "copy");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["copy.txt"]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        Assert.Equal(["copy.txt"], result.Modified);
        Assert.Empty(result.Renamed);
    }

    [Fact]
    public void CompareFiles_StagedDeletedBaselinePath_IsDeleted()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        RunGit(repo, "rm", "--quiet", "file.txt");
        var reader = new HandoffGit();

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["file.txt"]));

        Assert.Equal(GitFileChangesStatus.Known, result.Status);
        Assert.Equal(["file.txt"], result.Deleted);
        Assert.Empty(result.Uncertain);
    }

    [Fact]
    public void ClassifyWorktree_CopyDestinationInBaseline_IsUncertainNotRenamed()
    {
        // git status only emits C entries when status.renames=copies is configured; feed the classifier the porcelain shape directly instead of depending on repo config.
        var baseline = new HashSet<string>(StringComparer.Ordinal) { "copy.txt" };
        var classified = new HashSet<string>(StringComparer.Ordinal);
        List<string> deleted = [];
        List<GitRenamedFile> renamed = [];

        var ok = HandoffGit.ClassifyWorktree("C  copy.txt\0file.txt\0", baseline, classified, deleted, renamed, out var uncertain);

        Assert.True(ok);
        Assert.Equal(["copy.txt"], uncertain);
        Assert.Empty(renamed);
        Assert.Empty(deleted);
    }

    [Fact]
    public void CompareFiles_DiffOverflow_ReturnsUnknown()
    {
        var repo = InitRepo();
        var saved = RunGit(repo, "rev-parse", "--verify", "HEAD");
        CommitNewFile(repo, "file.txt", "committed change");
        var reader = new HandoffGit { StatusOutputLimitChars = 8 };

        var result = reader.CompareFiles(repo, saved, new GitChangedPaths(["file.txt"]));

        Assert.Equal(GitFileChangesStatus.Unknown, result.Status);
        Assert.Empty(result.Modified);
    }

    [Fact]
    public void Read_WhenGitUnavailable_ReturnsNull()
    {
        var repo = InitRepo();
        var emptyPath = _dir.Sub("empty-path");
        Directory.CreateDirectory(emptyPath);
        var reader = new HandoffGit(searchPath: emptyPath);

        var revision = reader.Read(repo);

        Assert.Null(revision);
    }

    [Fact]
    public void Read_WhenNotAGitRepository_ReturnsNull()
    {
        var plain = _dir.Sub("plain");
        Directory.CreateDirectory(plain);
        var reader = new HandoffGit();

        var revision = reader.Read(plain);

        Assert.Null(revision);
    }

    [Fact]
    public void Read_WhenRepositoryHasNoCommits_ReturnsNull()
    {
        var repo = _dir.Sub("empty-repo");
        Directory.CreateDirectory(repo);
        RunGit(repo, "init", "-b", "main");
        var reader = new HandoffGit();

        var revision = reader.Read(repo);

        Assert.Null(revision);
    }

    [Fact]
    public void BuildArguments_DisablesFsmonitorOnStatusControl()
    {
        var repo = InitRepo();
        var controlMarker = Path.Combine(repo, "fsmonitor-control.txt").Replace('\\', '/');
        var hook = Path.Combine(repo, "fsmonitor-hook.sh").Replace('\\', '/');
        File.WriteAllText(hook, $"#!/bin/sh\necho ran > \"{controlMarker}\"\n");
        RunGit(repo, "config", "core.fsmonitor", hook);

        // Control: plain git status invokes the fsmonitor hook.
        RunGit(repo, "status");
        Assert.True(File.Exists(controlMarker));

        File.Delete(controlMarker);
        // Guarded: BuildArguments disables core.fsmonitor so the hook does not run.
        RunGit(repo, HandoffGit.BuildArguments("status"));
        Assert.False(File.Exists(controlMarker));
    }

    [Fact]
    public void Read_OnNestedEmptyGitDir_ReturnsNull()
    {
        var parent = InitRepo("parent-repo");
        var nested = Path.Combine(parent, "nested");
        Directory.CreateDirectory(Path.Combine(nested, ".git"));
        var reader = new HandoffGit();

        var revision = reader.Read(nested);

        Assert.Null(revision);
    }

    [Fact]
    public void Read_WhenTagSharesBranchName_ReturnsPlainBranchName()
    {
        var repo = InitRepo("tag-collision");
        var expectedCommit = RunGit(repo, "rev-parse", "--verify", "HEAD");
        RunGit(repo, "tag", "main");
        var reader = new HandoffGit();

        var revision = reader.Read(repo);

        Assert.NotNull(revision);
        Assert.Equal(expectedCommit, revision.Commit);
        Assert.Equal("main", revision.Branch);
    }

    [Fact]
    public void Read_WhenGitExecutableInvalid_ReturnsNull()
    {
        var repo = InitRepo("bad-git");
        var fakeBin = _dir.Sub("fake-bin");
        Directory.CreateDirectory(fakeBin);
        File.WriteAllText(Path.Combine(fakeBin, OperatingSystem.IsWindows() ? "git.exe" : "git"), "not an executable");
        var reader = new HandoffGit(searchPath: fakeBin);

        var revision = reader.Read(repo);

        Assert.Null(revision);
    }

    [Fact]
    public void Read_WhenGitTimesOut_ReturnsNull()
    {
        var repo = InitRepo("timeout-git");
        var reader = new HandoffGit(timeout: TimeSpan.FromTicks(1));

        var revision = reader.Read(repo);

        Assert.Null(revision);
    }

    [Fact]
    public void BuildArguments_DisablesOptionalLocksFsmonitorAndExternalDiff()
    {
        var args = HandoffGit.BuildArguments("rev-parse", "--verify", "HEAD");

        Assert.Contains("--no-optional-locks", args);
        Assert.Contains("core.fsmonitor=false", args);
        Assert.Contains("diff.external=", args);
        Assert.Contains("gc.auto=0", args);
        Assert.Contains("rev-parse", args);
    }

    [Fact]
    public void Read_OnLinkedWorktreeWithGitFile_ReturnsCommitAndBranch()
    {
        var repo = InitRepo();
        var expectedCommit = RunGit(repo, "rev-parse", "--verify", "HEAD");
        var worktree = _dir.Sub("linked-worktree");
        RunGit(repo, "worktree", "add", "-b", "feature", worktree);
        Assert.True(File.Exists(Path.Combine(worktree, ".git")));
        var reader = new HandoffGit();

        var revision = reader.Read(worktree);

        Assert.NotNull(revision);
        Assert.Equal(expectedCommit, revision.Commit);
        Assert.Equal("feature", revision.Branch);
    }

    [Theory]
    [InlineData("not-a-commit")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    public void IsFullCommitId_InvalidValues_ReturnsFalse(string value) =>
        Assert.False(HandoffGit.IsFullCommitId(value));

    [Fact]
    public void Read_CleanRepo_ReturnsEmptyChangedPaths()
    {
        var repo = InitRepo("clean-paths");
        var reader = new HandoffGit();

        var revision = reader.Read(repo);

        Assert.NotNull(revision);
        Assert.NotNull(revision.ChangedPaths);
        Assert.Empty(revision.ChangedPaths.Paths);
        Assert.False(revision.ChangedPaths.Truncated);
    }

    [Fact]
    public void Read_WithStagedUnstagedUntrackedAndIgnored_DeduplicatesAndExcludesIgnored()
    {
        var repo = InitRepo("mixed-status");
        File.WriteAllText(Path.Combine(repo, ".gitignore"), "*.log\n");
        RunGit(repo, "add", ".gitignore");
        RunGit(repo, "-c", "commit.gpgsign=false", "commit", "-m", "add gitignore");

        // Staged + unstaged modification to the same file.
        File.WriteAllText(Path.Combine(repo, "file.txt"), "staged");
        RunGit(repo, "add", "file.txt");
        File.WriteAllText(Path.Combine(repo, "file.txt"), "unstaged");

        // Untracked file and ignored file.
        File.WriteAllText(Path.Combine(repo, "new.txt"), "untracked");
        File.WriteAllText(Path.Combine(repo, "ignored.log"), "secret");

        var revision = new HandoffGit().Read(repo);

        Assert.NotNull(revision);
        Assert.NotNull(revision.ChangedPaths);
        Assert.False(revision.ChangedPaths.Truncated);
        Assert.Equal(["file.txt", "new.txt"], revision.ChangedPaths.Paths);
    }

    [Fact]
    public void Read_WithRenamedFile_RecordsBothEndpoints()
    {
        var repo = InitRepo("renamed");
        RunGit(repo, "mv", "file.txt", "moved.txt");

        var revision = new HandoffGit().Read(repo);

        Assert.NotNull(revision);
        Assert.NotNull(revision.ChangedPaths);
        Assert.Equal(["file.txt", "moved.txt"], revision.ChangedPaths.Paths);
    }

    [Fact]
    public void Read_WithSpacesAndUnicodePaths_PreservesLiteralPaths()
    {
        var repo = InitRepo("unicode-paths");
        var relative = "docs/caf\u00E9 notes \u65E5.txt";
        var full = Path.Combine(repo, "docs", "caf\u00E9 notes \u65E5.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, "hello");

        var revision = new HandoffGit().Read(repo);

        Assert.NotNull(revision);
        Assert.NotNull(revision.ChangedPaths);
        Assert.Contains(relative, revision.ChangedPaths.Paths);
    }

    [Fact]
    public void Read_WhenStatusFailsOnCorruptIndex_ReturnsNullChangedPaths()
    {
        var repo = InitRepo("corrupt-index");
        File.WriteAllText(Path.Combine(repo, ".git", "index"), "not-a-valid-index");

        var revision = new HandoffGit().Read(repo);

        Assert.NotNull(revision);
        Assert.Null(revision.ChangedPaths);
    }

    [Theory]
    [InlineData("MM file.txt")]
    [InlineData("bad")]
    [InlineData("XX")]
    [InlineData("R  new.txt\0")]
    [InlineData("C  copy.txt\0")]
    [InlineData("?? \0")]
    [InlineData("?? line1\nline2\0")]
    [InlineData("?? line1\rline2\0")]
    [InlineData("R  new.txt\0old\nname.txt\0")]
    public void ParseStatus_MalformedOutput_ReturnsNull(string stdout) =>
        Assert.Null(HandoffGit.ParseStatus(stdout));

    [Fact]
    public void Read_WithWorktreeRenameViaIntentToAdd_RecordsBothEndpoints()
    {
        var repo = InitRepo("worktree-renamed");
        File.WriteAllText(Path.Combine(repo, "my notes.txt"), "hello world content for rename detection");
        RunGit(repo, "add", "my notes.txt");
        RunGit(repo, "-c", "commit.gpgsign=false", "commit", "-m", "add notes");
        File.Move(Path.Combine(repo, "my notes.txt"), Path.Combine(repo, "moved.txt"));
        RunGit(repo, "add", "-N", "moved.txt");

        var revision = new HandoffGit().Read(repo);

        Assert.NotNull(revision);
        Assert.NotNull(revision.ChangedPaths);
        Assert.Equal(["moved.txt", "my notes.txt"], revision.ChangedPaths.Paths);
    }

    [Fact]
    public void Read_WhenStatusStdoutExceedsLimit_KeepsCompletePrefixAndMarksTruncated()
    {
        var repo = InitRepo("status-overflow");
        File.WriteAllText(Path.Combine(repo, "0-short.txt"), "1");
        File.WriteAllText(Path.Combine(repo, "z-very-long-untracked-filename-for-overflow.txt"), "x");
        var reader = new HandoffGit { StatusOutputLimitChars = 25 };

        var revision = reader.Read(repo);

        Assert.NotNull(revision);
        Assert.NotNull(revision.ChangedPaths);
        Assert.True(revision.ChangedPaths.Truncated);
        Assert.Contains("0-short.txt", revision.ChangedPaths.Paths);
        Assert.DoesNotContain("z-very-long-untracked-filename-for-overflow.txt", revision.ChangedPaths.Paths);
    }

    [Fact]
    public void ParseStatus_WorktreeRename_RecordsBothEndpoints()
    {
        var parsed = HandoffGit.ParseStatus(" R moved.txt\0my notes.txt\0");

        Assert.NotNull(parsed);
        Assert.False(parsed.Truncated);
        Assert.Equal(["moved.txt", "my notes.txt"], parsed.Paths);
    }

    [Fact]
    public void ParseStatus_AllowIncompleteTail_DropsPartialRecordAndHalfRename()
    {
        var parsed = HandoffGit.ParseStatus("M  first.txt\0R  new.txt\0old", allowIncompleteTail: true);

        Assert.NotNull(parsed);
        Assert.True(parsed.Truncated);
        Assert.Equal(["first.txt"], parsed.Paths);
    }

    [Fact]
    public void ParseStatus_DeduplicatesRepeatedAndRenameEndpoints()
    {
        var parsed = HandoffGit.ParseStatus("RM new.txt\0old.txt\0D  dup.txt\0?? dup.txt\0");

        Assert.NotNull(parsed);
        Assert.False(parsed.Truncated);
        Assert.Equal(["dup.txt", "new.txt", "old.txt"], parsed.Paths);
    }
}
