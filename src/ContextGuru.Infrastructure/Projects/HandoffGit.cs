using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using ContextGuru.Core.Projects;
using ContextGuru.Infrastructure.Install;

namespace ContextGuru.Infrastructure.Projects;

/// <summary>Reads the current Git commit and optional branch for a project without modifying repository state.</summary>
public sealed class HandoffGit(string? searchPath = null, TimeSpan? timeout = null) : IGitRevisionReader
{
    static readonly AgentCliSpec GitSpec = new("git", "Git", ["git.exe"]);
    static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);
    const int MaxOutputChars = 4096;

    readonly string? _searchPath = searchPath;
    readonly TimeSpan _timeout = timeout ?? DefaultTimeout;

    public GitRevision? Read(string projectPath)
    {
        var gitMarker = Path.Combine(projectPath, ".git");
        if (!Directory.Exists(gitMarker) && !File.Exists(gitMarker))
        {
            return null;
        }

        var gitPath = AgentCli.TryFind(GitSpec, _searchPath ?? Environment.GetEnvironmentVariable("PATH"));
        if (gitPath is null)
        {
            return null;
        }

        var commit = RunReadOnly(gitPath, projectPath, "rev-parse", "--verify", "HEAD");
        if (commit is null || !IsFullCommitId(commit))
        {
            return null;
        }

        var branch = RunReadOnly(gitPath, projectPath, "symbolic-ref", "--quiet", "--short", "HEAD");
        return new GitRevision(commit, string.IsNullOrWhiteSpace(branch) ? null : branch);
    }

    internal static string[] BuildArguments(params string[] commandArgs) =>
        ["--no-optional-locks", "-c", "core.fsmonitor=false", "-c", "diff.external=", "-c", "gc.auto=0", "-c", "core.pager=cat", .. commandArgs];

    string? RunReadOnly(string gitPath, string workingDirectory, params string[] commandArgs)
    {
        var info = new ProcessStartInfo(gitPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
        };
        foreach (var arg in BuildArguments(commandArgs))
        {
            info.ArgumentList.Add(arg);
        }
        info.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";

        Process process;
        try
        {
            process = Process.Start(info)!;
        }
        catch (Exception e) when (e is Win32Exception or IOException or InvalidOperationException)
        {
            return null;
        }

        using (process)
        {
            process.StandardInput.Close();
            using var cts = new CancellationTokenSource(_timeout);
            try
            {
                var stdout = ReadBoundedAsync(process.StandardOutput, cts.Token);
                var stderr = ReadBoundedAsync(process.StandardError, cts.Token);
                var waitTask = process.WaitForExitAsync(cts.Token);
                var pending = new List<Task> { waitTask, stdout, stderr };
                while (pending.Count > 0)
                {
                    var finished = Task.WhenAny(pending).GetAwaiter().GetResult();
                    if (finished.IsFaulted || finished.IsCanceled)
                    {
                        finished.GetAwaiter().GetResult();
                    }
                    pending.Remove(finished);
                }

                if (process.ExitCode != 0)
                {
                    return null;
                }
                var text = stdout.GetAwaiter().GetResult();
                return text?.Trim();
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or InvalidOperationException)
            {
                TryKillTree(process);
                return null;
            }
        }
    }

    static bool IsFullCommitId(string value) =>
        value.Length is 40 or 64 && value.All(Uri.IsHexDigit);

    static async Task<string?> ReadBoundedAsync(StreamReader reader, CancellationToken ct)
    {
        var buffer = new char[1024];
        var result = new StringBuilder();
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0)
            {
                return result.ToString();
            }
            if (result.Length + read > MaxOutputChars)
            {
                throw new IOException("Git output exceeded limit.");
            }
            result.Append(buffer, 0, read);
        }
    }

    static void TryKillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (InvalidOperationException)
        {
            // Process already exited.
        }
    }
}
