using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using ContextGuru.Core.Install;

namespace ContextGuru.Infrastructure.Install;

/// <summary>How to find and run one agent CLI: its command name, product name, Windows file names and home-folder variable (null when only used for detection).</summary>
internal sealed record AgentCliSpec(string Command, string DisplayName, IReadOnlyList<string> WindowsFileNames, string? HomeVariable = null, string? InstallHint = null);

/// <summary>The CLI specifications for the agents that have a local CLI.</summary>
internal static class AgentCliSpecs
{
    internal static readonly AgentCliSpec Claude = new("claude", "Claude Code CLI", ["claude.exe", "claude.cmd"]);
    internal static readonly AgentCliSpec Codex = new("codex", "Codex CLI", ["codex.exe", "codex.cmd"], "CODEX_HOME");
    internal static readonly AgentCliSpec Antigravity = new("agy", "Antigravity CLI", ["agy.exe", "agy.cmd"]);
    internal static readonly AgentCliSpec OpenCode = new("opencode", "OpenCode CLI", ["opencode.exe", "opencode.cmd"], "XDG_CONFIG_HOME");
    internal static readonly AgentCliSpec Grok = new("grok", "Grok Build CLI", ["grok.exe", "grok.cmd"], "GROK_HOME",
        "Install the Grok Build CLI and add its bin folder to the PATH.");
    internal static readonly AgentCliSpec Muse = new("muse", "Muse Code CLI", ["muse.exe", "muse.cmd"], "XDG_CONFIG_HOME");

    internal static AgentCliSpec? ForAgent(string agent) => agent switch
    {
        "claude" => Claude,
        "codex" => Codex,
        "antigravity" => Antigravity,
        "opencode" => OpenCode,
        "grok" => Grok,
        "muse" => Muse,
        _ => null,
    };
}

/// <summary>Process helpers shared by the registrars that drive an agent's own CLI.</summary>
internal static class AgentCli
{
    /// <summary>Finds the CLI by hand in the fully qualified PATH entries, so one in the current folder is never run.</summary>
    internal static string Find(AgentCliSpec spec, string? searchPath) =>
        TryFind(spec, searchPath) ?? throw new InstallerException(spec.InstallHint is { } hint
            ? $"Could not find {spec.Command} on the PATH. {hint}"
            : $"Could not find {spec.Command} on the PATH. Install the {spec.DisplayName} and try again.");

    internal static string? TryFind(AgentCliSpec spec, string? searchPath)
    {
        IReadOnlyList<string> names = OperatingSystem.IsWindows() ? spec.WindowsFileNames : [spec.Command];
        var folders = (searchPath ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var folder in folders.Where(Path.IsPathFullyQualified))
        {
            foreach (var name in names)
            {
                var path = Path.Combine(folder, name);
                if (File.Exists(path))
                {
                    return path;
                }
            }
        }
        return null;
    }

    static readonly TimeSpan ProcessTimeout = TimeSpan.FromSeconds(30);
    const int MaxOutputChars = 1024 * 1024;

    // The CLI rewrites the config itself. Take a backup first and drop it if the config equals it afterwards (a no-op or a failed run).
    internal static void RunWithBackup(string configPath, Action run)
    {
        var backup = Path.Exists(configPath) ? AtomicFileWriter.FreeBackupName(configPath) : null;
        if (backup is not null)
        {
            CopyWithPermissions(configPath, backup);
        }
        try
        {
            run();
        }
        finally
        {
            if (backup is not null && AtomicFileWriter.ReadBytes(configPath) is { } after && after.AsSpan().SequenceEqual(File.ReadAllBytes(backup)))
            {
                // Keep delete working even if the source carried the read-only attribute.
                File.SetAttributes(backup, FileAttributes.Normal);
                File.Delete(backup);
            }
        }
    }

    static void CopyWithPermissions(string sourcePath, string destinationPath)
    {
        if (OperatingSystem.IsWindows())
        {
            var sourceInfo = new FileInfo(sourcePath);
            var sourceAcl = sourceInfo.GetAccessControl(AccessControlSections.Access);
            var security = new FileSecurity();
            security.SetSecurityDescriptorBinaryForm(sourceAcl.GetSecurityDescriptorBinaryForm(), AccessControlSections.Access);
            using var source = File.OpenRead(sourcePath);
            using var destination = new FileInfo(destinationPath).Create(
                FileMode.CreateNew, FileSystemRights.WriteData, FileShare.None, 4096, FileOptions.None, security);
            source.CopyTo(destination);
            return;
        }
        File.Copy(sourcePath, destinationPath);
    }

    internal static void RunChecked(AgentCliSpec spec, string cliPath, string home, params string[] args) =>
        RunCheckedIn(spec, cliPath, home, home, args);

    internal static void RunCheckedIn(AgentCliSpec spec, string cliPath, string home, string workingDirectory, params string[] args)
    {
        var (code, _, stderr) = RunIn(spec, cliPath, home, workingDirectory, args);
        if (code != 0)
        {
            throw new InstallerException(FailureMessage(spec, args, code, stderr));
        }
    }

    // The CLI normally explains itself on stderr. Without it, name the call and the exit code.
    internal static string FailureMessage(AgentCliSpec spec, string[] args, int code, string stderr) =>
        stderr.Trim() is { Length: > 0 } message ? message : $"{string.Join(' ', args.Take(2).Prepend(spec.Command))} failed with exit code {code}.";

    // Both streams are captured, so nothing from the CLI reaches our stdout.
    // Arguments must be literals we control: a .cmd shim runs through cmd.exe, which does not escape its metacharacters.
    internal static (int Code, string Stdout, string Stderr) Run(AgentCliSpec spec, string cliPath, string home, params string[] args) =>
        RunIn(spec, cliPath, home, home, args);

    internal static (int Code, string Stdout, string Stderr) RunIn(AgentCliSpec spec, string cliPath, string home, string workingDirectory, params string[] args) =>
        RunCore(spec, cliPath, home, workingDirectory, ProcessTimeout, MaxOutputChars, args);

    internal static (int Code, string Stdout, string Stderr) RunCore(AgentCliSpec spec, string cliPath, string home, string workingDirectory,
        TimeSpan timeout, int maxOutputChars, string[] args)
    {
        var info = new ProcessStartInfo(cliPath)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WorkingDirectory = workingDirectory,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }
        if (spec.HomeVariable is { } homeVariable)
        {
            info.Environment[homeVariable] = home;
        }

        Process process;
        try
        {
            process = Process.Start(info)!;
        }
        catch (Win32Exception e)
        {
            throw new InstallerException($"Could not start {cliPath}: {e.Message}");
        }
        using (process)
        {
            process.StandardInput.Close();
            using var cts = new CancellationTokenSource(timeout);
            try
            {
                var stdout = ReadBoundedAsync(spec.Command, process.StandardOutput, maxOutputChars, cts.Token);
                var stderr = ReadBoundedAsync(spec.Command, process.StandardError, maxOutputChars, cts.Token);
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
                return (process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
            }
            catch (OperationCanceledException)
            {
                TryKillTree(process);
                throw new InstallerException($"Timed out waiting for {spec.Command}.");
            }
            catch (InstallerException)
            {
                TryKillTree(process);
                throw;
            }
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
            // Process already exited while redirected streams stayed open or before termination.
        }
    }

    static async Task<string> ReadBoundedAsync(string command, StreamReader reader, int maxOutputChars, CancellationToken ct)
    {
        var buffer = new char[4096];
        var result = new System.Text.StringBuilder();
        while (true)
        {
            var read = await reader.ReadAsync(buffer.AsMemory(0, buffer.Length), ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }
            if (result.Length + read > maxOutputChars)
            {
                throw new InstallerException($"{command} produced more than {maxOutputChars} characters of output.");
            }
            result.Append(buffer, 0, read);
        }
        return result.ToString();
    }
}
